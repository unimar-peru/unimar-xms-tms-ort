using FluentAssertions;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Test.Adapters;

public sealed class AdapterSettingsTest
{
    [Fact]
    public void Los_valores_por_omision_son_apagado_y_un_circuito_prudente()
    {
        var settings = new AdapterSettings();

        settings.Enabled.Should().BeFalse();
        settings.CallTimeout.Should().Be(TimeSpan.FromSeconds(30));
        settings.OrderTimeout.Should().Be(TimeSpan.FromSeconds(90), "propuesta D-035, por medir");
        settings.CircuitBreaker.FailureRatio.Should().Be(0.5);
        settings.CircuitBreaker.MinimumThroughput.Should().Be(5);
    }

    [Fact]
    public void Las_claves_se_resuelven_por_codigo_y_sin_seccion_el_adaptador_esta_apagado()
    {
        var catalog = new AdapterSettingsCatalog(new XmsOptions
        {
            Adapters = { ["eco-tst-00"] = new AdapterSettings { Enabled = true, CallTimeout = TimeSpan.FromSeconds(3) } },
        });

        catalog.For(AdapterCode.Parse("ECO-TST-00")).CallTimeout.Should().Be(TimeSpan.FromSeconds(3));
        catalog.For(AdapterCode.Parse("LGW-ORT-06")).Enabled.Should().BeFalse();
        catalog.Enabled().Should().ContainSingle().Which.ToString().Should().Be("ECO-TST-00");
        catalog.Configured.Should().ContainSingle();
    }

    [Theory]
    [InlineData("00:00:00")]
    [InlineData("-00:00:05")]
    public void Un_tope_de_orden_que_no_es_positivo_hace_fallar_el_arranque_con_la_clave(string orderTimeout)
    {
        var options = new XmsOptions { Adapters = { ["ECO-TST-00"] = new AdapterSettings { OrderTimeout = TimeSpan.Parse(orderTimeout, System.Globalization.CultureInfo.InvariantCulture) } } };

        FluentActions.Invoking(() => new AdapterSettingsCatalog(options))
            .Should().Throw<InvalidOperationException>().WithMessage("Xms:Adapters:ECO-TST-00:OrderTimeout debe ser mayor que cero.");
    }

    [Theory]
    [InlineData("00:00:00")]
    [InlineData("-00:00:05")]
    public void Un_plazo_de_llamada_que_no_es_positivo_hace_fallar_el_arranque_con_la_clave(string callTimeout)
    {
        var options = new XmsOptions { Adapters = { ["ECO-TST-00"] = new AdapterSettings { CallTimeout = TimeSpan.Parse(callTimeout, System.Globalization.CultureInfo.InvariantCulture) } } };

        FluentActions.Invoking(() => new AdapterSettingsCatalog(options))
            .Should().Throw<InvalidOperationException>().WithMessage("Xms:Adapters:ECO-TST-00:CallTimeout debe ser mayor que cero.");
    }

    public static TheoryData<string, Action<CircuitBreakerSettings>> InvalidBreakers => new()
    {
        { "FailureRatio", b => b.FailureRatio = 0 },
        { "FailureRatio", b => b.FailureRatio = -0.1 },
        { "FailureRatio", b => b.FailureRatio = 1.01 },
        { "FailureRatio", b => b.FailureRatio = double.NaN },
        { "MinimumThroughput", b => b.MinimumThroughput = 1 },
        { "MinimumThroughput", b => b.MinimumThroughput = 0 },
        { "SamplingDuration", b => b.SamplingDuration = TimeSpan.FromMilliseconds(499) },
        { "SamplingDuration", b => b.SamplingDuration = TimeSpan.Zero },
        { "BreakDuration", b => b.BreakDuration = TimeSpan.FromMilliseconds(499) },
        { "BreakDuration", b => b.BreakDuration = TimeSpan.FromSeconds(-1) },
    };

    [Theory]
    [MemberData(nameof(InvalidBreakers))]
    public void Un_valor_invalido_del_breaker_hace_fallar_el_arranque_con_la_clave_y_no_la_primera_orden(string key, Action<CircuitBreakerSettings> invalidate)
    {
        var settings = new AdapterSettings();
        invalidate(settings.CircuitBreaker);
        var options = new XmsOptions { Adapters = { ["ECO-TST-00"] = settings } };

        FluentActions.Invoking(() => new AdapterSettingsCatalog(options))
            .Should().Throw<InvalidOperationException>().WithMessage($"Xms:Adapters:ECO-TST-00:CircuitBreaker:{key}*");
    }

    [Theory]
    [InlineData(1.0, 2, 500)]
    [InlineData(0.01, 2, 500)]
    public void Los_limites_validos_del_breaker_se_aceptan_justo_en_el_borde(double ratio, int throughput, int milliseconds)
    {
        var breaker = new CircuitBreakerSettings
        {
            FailureRatio = ratio, MinimumThroughput = throughput,
            SamplingDuration = TimeSpan.FromMilliseconds(milliseconds), BreakDuration = TimeSpan.FromMilliseconds(milliseconds),
        };

        breaker.Problem().Should().BeNull();
        new AdapterSettings().Problem().Should().BeNull("los valores por omisión son válidos");
    }

    [Fact]
    public void Una_vigilancia_de_huerfanas_invalida_sigue_haciendo_fallar_el_arranque()
    {
        var options = new XmsOptions { Adapters = { ["ECO-TST-00"] = new AdapterSettings { OrphanWatch = { MaxPerSweep = 0 } } } };

        FluentActions.Invoking(() => new AdapterSettingsCatalog(options))
            .Should().Throw<InvalidOperationException>().WithMessage("*OrphanWatch:MaxPerSweep*");
    }

    [Fact]
    public void Una_clave_que_no_es_un_codigo_hace_fallar_el_arranque()
    {
        FluentActions.Invoking(() => new AdapterSettingsCatalog(new XmsOptions { Adapters = { ["no-es-codigo"] = new AdapterSettings() } }))
            .Should().Throw<InvalidOperationException>().WithMessage("*no-es-codigo*");
    }

    [Fact]
    public void Los_codigos_encendidos_salen_ordenados()
    {
        var catalog = new AdapterSettingsCatalog(new XmsOptions
        {
            Adapters =
            {
                ["LGW-ORT-06"] = new AdapterSettings { Enabled = true },
                ["ECO-TST-00"] = new AdapterSettings { Enabled = true },
            },
        });

        catalog.Enabled().Select(code => code.ToString()).Should().Equal("ECO-TST-00", "LGW-ORT-06");
    }

    [Fact]
    public void El_candado_de_lider_tiene_valores_por_omision_y_un_relevo_igual_a_latido_mas_plazo()
    {
        var leader = new AdapterSettings().Leader;

        leader.AcquireInterval.Should().Be(TimeSpan.FromSeconds(10), "propuesta D-036, por medir");
        leader.HeartbeatInterval.Should().Be(TimeSpan.FromSeconds(2));
        leader.HeartbeatTimeout.Should().Be(TimeSpan.FromSeconds(2));
        leader.TakeoverDelay.Should().Be(TimeSpan.FromSeconds(4));
        leader.Problem().Should().BeNull();
    }

    [Theory]
    [InlineData("AcquireInterval", "Leader:AcquireInterval")]
    [InlineData("HeartbeatInterval", "Leader:HeartbeatInterval")]
    [InlineData("HeartbeatTimeout", "Leader:HeartbeatTimeout")]
    public void Un_valor_del_candado_menor_a_un_segundo_hace_fallar_el_arranque_con_la_clave(string property, string key)
    {
        var leader = new LeaderSettings();
        typeof(LeaderSettings).GetProperty(property)!.SetValue(leader, TimeSpan.FromMilliseconds(500));
        var options = new XmsOptions { Adapters = { ["ECO-TST-00"] = new AdapterSettings { Leader = leader } } };

        FluentActions.Invoking(() => new AdapterSettingsCatalog(options)).Should().Throw<InvalidOperationException>().WithMessage($"*ECO-TST-00:{key}*");
    }
}
