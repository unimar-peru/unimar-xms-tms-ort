using FluentAssertions;
using Unimar.Xms.Application.Adapters;

namespace Unimar.Xms.Application.Test.Adapters;

/// <summary>La coherencia entre el plazo del manejador y lo que tarda una ORDEN en el adaptador (D-034, D-035).</summary>
public sealed class HandlerTimeoutPolicyTest
{
    private sealed record Plan
    {
        public int Wait { get; init; }

        public int Call { get; init; }

        public int MaxCalls { get; init; } = 1;

        public int OrderSeconds { get; init; } = 3600;

        public string Code { get; init; } = "LGW-ORT-06";
    }

    private static ProviderCallBudget Budget(Plan plan) =>
        new(Domain.Adapters.AdapterCode.Parse(plan.Code), TimeSpan.FromSeconds(plan.Wait), $"Xms:Adapters:{plan.Code}:RateLimit:MaxWait", TimeSpan.FromSeconds(plan.Call), plan.MaxCalls, TimeSpan.FromSeconds(plan.OrderSeconds));

    private static readonly TimeSpan Margin = HandlerTimeoutPolicy.Margin;

    [Fact]
    public void El_margen_es_de_10_segundos()
    {
        Margin.Should().Be(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Una_llamada_cubierta_por_espera_mas_plazo_mas_margen_es_coherente()
    {
        HandlerTimeoutPolicy.Problems(TimeSpan.FromSeconds(90), [Budget(new Plan { Wait = 30, Call = 30 })]).Should().BeEmpty();
    }

    [Fact]
    public void Sin_adaptadores_con_presupuesto_no_hay_nada_que_comparar()
    {
        HandlerTimeoutPolicy.Problems(TimeSpan.FromSeconds(1), []).Should().BeEmpty();
    }

    [Theory]
    [InlineData(70)]
    [InlineData(30)]
    public void Un_plazo_igual_o_menor_que_el_peor_caso_mas_margen_es_incoherente(int handlerSeconds)
    {
        var problems = HandlerTimeoutPolicy.Problems(TimeSpan.FromSeconds(handlerSeconds), [Budget(new Plan { Wait = 30, Call = 30 })]);

        problems.Should().ContainSingle().Which.Should().Contain("Messaging:Kafka:HandlerTimeout").And.Contain("00:00:30").And.Contain("00:00:10").And.Contain("00:01:10");
    }

    [Fact]
    public void Con_varias_llamadas_por_orden_el_peor_caso_es_el_producto()
    {
        var budget = Budget(new Plan { Wait = 30, Call = 30, MaxCalls = 4 });

        budget.WorstCasePerOrder.Should().Be(TimeSpan.FromSeconds(240));
        HandlerTimeoutPolicy.Problems(TimeSpan.FromSeconds(72), [budget]).Should().ContainSingle("72 s cubre UNA llamada pero no cuatro");
        HandlerTimeoutPolicy.Problems(TimeSpan.FromSeconds(251), [budget]).Should().BeEmpty();
        HandlerTimeoutPolicy.Problems(TimeSpan.FromSeconds(250), [budget]).Should().ContainSingle("240 + 10 = 250 no es menor que 250");
    }

    [Fact]
    public void El_tope_de_la_orden_acota_el_peor_caso_y_es_lo_que_el_manejador_debe_cubrir()
    {
        var budget = Budget(new Plan { Wait = 30, Call = 30, MaxCalls = 4, OrderSeconds = 90 });

        budget.Effective.Should().Be(TimeSpan.FromSeconds(90), "min(90, 240)");
        HandlerTimeoutPolicy.Problems(TimeSpan.FromSeconds(120), [budget]).Should().BeEmpty("90 + 10 = 100 < 120");
        HandlerTimeoutPolicy.Problems(TimeSpan.FromSeconds(100), [budget]).Should().ContainSingle("90 + 10 = 100 no es menor que 100");
        HandlerTimeoutPolicy.Problems(TimeSpan.FromSeconds(72), [budget]).Should().ContainSingle();
    }

    [Fact]
    public void Si_el_peor_caso_es_menor_que_el_tope_de_la_orden_manda_el_peor_caso()
    {
        var budget = Budget(new Plan { Wait = 5, Call = 5, MaxCalls = 2, OrderSeconds = 90 });

        budget.Effective.Should().Be(TimeSpan.FromSeconds(20));
        HandlerTimeoutPolicy.Problems(TimeSpan.FromSeconds(31), [budget]).Should().BeEmpty();
        HandlerTimeoutPolicy.Problems(TimeSpan.FromSeconds(30), [budget]).Should().ContainSingle();
    }

    [Fact]
    public void Un_numero_de_llamadas_menor_que_uno_se_trata_como_una()
    {
        Budget(new Plan { Wait = 10, Call = 10, MaxCalls = 0 }).WorstCasePerOrder.Should().Be(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void El_mensaje_nombra_los_valores_y_las_claves_a_cambiar()
    {
        var problem = HandlerTimeoutPolicy.Problems(TimeSpan.FromSeconds(30), [Budget(new Plan { Wait = 30, Call = 20, MaxCalls = 4, OrderSeconds = 90 })]).Single();

        problem.Should().Contain($"{HandlerTimeoutPolicy.HandlerTimeoutKey} (00:00:30)")
            .And.Contain("Xms:Adapters:LGW-ORT-06:OrderTimeout (00:01:30)")
            .And.Contain("Xms:Adapters:LGW-ORT-06:RateLimit:MaxWait (00:00:30)")
            .And.Contain("Xms:Adapters:LGW-ORT-06:CallTimeout (00:00:20)")
            .And.Contain("4 llamadas por orden = 00:03:20")
            .And.Contain("margen (00:00:10)")
            .And.Contain("= 00:01:40");
    }

    [Fact]
    public void Con_varios_adaptadores_se_reporta_cada_uno_incoherente()
    {
        var problems = HandlerTimeoutPolicy.Problems(TimeSpan.FromSeconds(60), [Budget(new Plan { Wait = 10, Call = 10, Code = "AAA-BBB-01" }), Budget(new Plan { Wait = 30, Call = 30, Code = "CCC-DDD-02" }), Budget(new Plan { Wait = 40, Call = 20, Code = "EEE-FFF-03" })]);

        problems.Should().HaveCount(2);
        problems[0].Should().Contain("CCC-DDD-02");
        problems[1].Should().Contain("EEE-FFF-03");
    }

    [Fact]
    public void El_presupuesto_de_una_llamada_suma_espera_y_plazo()
    {
        Budget(new Plan { Wait = 12, Call = 30 }).Total.Should().Be(TimeSpan.FromSeconds(42));
    }
}
