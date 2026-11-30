using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Infrastructure.Messaging;

namespace Unimar.Xms.Infrastructure.Test.Messaging;

/// <summary>Al arrancar, el plazo del manejador debe cubrir espera del limitador + plazo HTTP + margen de cada adaptador encendido (D-034).</summary>
public sealed class HandlerTimeoutGuardTest
{
    private sealed class BudgetedModule(AdapterCode code, int waitSeconds, int callSeconds) : IAdapterModule, IProviderCallBudgetSource
    {
        public AdapterCode Code => code;

        public AdapterComponents Create(IServiceProvider services) => new(null!, null!, null!, null!, null!, null!, null!);

        public int MaxCalls { get; init; } = 1;

        public int OrderSeconds { get; init; } = 3600;

        public ProviderCallBudget CallBudget(IServiceProvider services) =>
            new(code, TimeSpan.FromSeconds(waitSeconds), $"Xms:Adapters:{code}:RateLimit:MaxWait", TimeSpan.FromSeconds(callSeconds), MaxCalls, TimeSpan.FromSeconds(OrderSeconds));
    }

    private static readonly AdapterCode Lgw = AdapterCatalog.LogawareOrt06;
    private static readonly IServiceProvider Services = new ServiceCollection().BuildServiceProvider();

    private static KafkaOptions Kafka(int handlerSeconds, bool enabled = true) =>
        new() { BootstrapServers = enabled ? "localhost:9092" : string.Empty, HandlerTimeout = TimeSpan.FromSeconds(handlerSeconds) };

    private static ProviderCallBudgets Budgets(IAdapterModule[] modules, params string[] enabled) => new(modules, Enabled(enabled), Services);

    private static AdapterSettingsCatalog Enabled(params string[] codes) =>
        new(new XmsOptions { Adapters = codes.ToDictionary(c => c, _ => new AdapterSettings { Enabled = true }, StringComparer.OrdinalIgnoreCase) });

    [Fact]
    public void Valores_coherentes_arrancan()
    {
        var act = () => HandlerTimeoutGuard.Verify(Kafka(90), Budgets([new BudgetedModule(Lgw, 30, 30)], "LGW-ORT-06"));

        act.Should().NotThrow();
    }

    [Fact]
    public void Valores_incoherentes_hacen_fallar_el_arranque_con_los_tres_valores()
    {
        var act = () => HandlerTimeoutGuard.Verify(Kafka(30), Budgets([new BudgetedModule(Lgw, 30, 30)], "LGW-ORT-06"));

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Messaging:Kafka:HandlerTimeout (00:00:30)*RateLimit:MaxWait (00:00:30)*CallTimeout (00:00:30)*margen (00:00:10)*00:01:10*");
    }

    [Fact]
    public void Un_plazo_que_cubre_una_llamada_pero_no_las_cuatro_de_la_orden_hace_fallar_el_arranque()
    {
        var act = () => HandlerTimeoutGuard.Verify(Kafka(72), Budgets([new BudgetedModule(Lgw, 30, 30) { MaxCalls = 4 }], "LGW-ORT-06"));

        act.Should().Throw<InvalidOperationException>().WithMessage("*Messaging:Kafka:HandlerTimeout (00:01:12)*4 llamadas por orden = 00:04:00*00:04:10*");
    }

    [Fact]
    public void El_tope_de_la_orden_acota_lo_que_el_manejador_debe_cubrir()
    {
        var module = new BudgetedModule(Lgw, 30, 30) { MaxCalls = 4, OrderSeconds = 90 };

        var cubre = () => HandlerTimeoutGuard.Verify(Kafka(120), Budgets([module], "LGW-ORT-06"));
        var noCubre = () => HandlerTimeoutGuard.Verify(Kafka(95), Budgets([module], "LGW-ORT-06"));

        cubre.Should().NotThrow("min(90, 240) + 10 = 100 < 120");
        noCubre.Should().Throw<InvalidOperationException>().WithMessage("*OrderTimeout (00:01:30)*00:01:40*");
    }

    [Fact]
    public void El_valor_por_omision_del_bloque_30_s_no_alcanza_para_los_valores_por_omision_del_adaptador()
    {
        var act = () => HandlerTimeoutGuard.Verify(new KafkaOptions { BootstrapServers = "localhost:9092" }, Budgets([new BudgetedModule(Lgw, 30, 30)], "LGW-ORT-06"));

        act.Should().Throw<InvalidOperationException>("el valor por omisión del paquete (30 s) igualaría a MaxWait: el manejador vencería antes que el limitador");
    }

    [Fact]
    public void Un_adaptador_apagado_no_cuenta()
    {
        var act = () => HandlerTimeoutGuard.Verify(Kafka(30), Budgets([new BudgetedModule(Lgw, 30, 30)]));

        act.Should().NotThrow();
    }

    [Fact]
    public void Un_adaptador_sin_presupuesto_no_cuenta()
    {
        var act = () => HandlerTimeoutGuard.Verify(Kafka(1), Budgets([new FakeModule(TestHost.Eco)], "ECO-TST-00"));

        act.Should().NotThrow();
    }

    [Fact]
    public void Sin_Kafka_el_consumidor_esta_inerte_y_no_hay_plazo_que_validar()
    {
        var act = () => HandlerTimeoutGuard.Verify(Kafka(30, enabled: false), Budgets([new BudgetedModule(Lgw, 30, 30)], "LGW-ORT-06"));

        act.Should().NotThrow();
    }

    [Fact]
    public async Task El_host_registra_el_guardian_y_su_arranque_falla_con_valores_incoherentes()
    {
        var configuration = new ConfigurationBuilder()
            .AddConfiguration(TestHost.Config(withDatabase: true, ecoEnabled: false, kafka: "localhost:9092"))
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Messaging:Kafka:SecurityProtocol"] = "Plaintext",
                ["Messaging:Kafka:AllowPlaintext"] = "true",
                ["Messaging:Kafka:HandlerTimeout"] = "00:00:30",
            })
            .Build();
        var services = TestHost.Services(configuration);
        services.AddSingleton<IAdapterModule>(new BudgetedModule(Lgw, 30, 30));
        services.AddSingleton(new AdapterSettingsCatalog(new XmsOptions { Adapters = { ["LGW-ORT-06"] = new AdapterSettings { Enabled = true } } }));
        await using var provider = services.BuildServiceProvider();

        var guard = provider.GetServices<IHostedService>().Single(s => s.GetType().Name == nameof(HandlerTimeoutGuard));
        var start = () => guard.StartAsync(CancellationToken.None);

        await start.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Messaging:Kafka:HandlerTimeout*");
    }

    [Fact]
    public async Task El_guardian_va_antes_que_el_consumo_gobernado_por_el_candado_de_lider()
    {
        var services = TestHost.Services(TestHost.Config(withDatabase: true, ecoEnabled: false, kafka: "localhost:9092"));
        await using var provider = services.BuildServiceProvider();

        var order = provider.GetServices<IHostedService>().Select(s => s.GetType().Name).ToList();

        order.IndexOf(nameof(HandlerTimeoutGuard)).Should().BeGreaterThan(-1);
        order.Should().NotContain(nameof(KafkaConsumerHost), "el anfitrión del bloque arrancaría en todas las réplicas (D-036)");
        order.IndexOf(nameof(LeaderGatedConsumers)).Should().BeGreaterThan(order.IndexOf(nameof(HandlerTimeoutGuard)));
    }
}
