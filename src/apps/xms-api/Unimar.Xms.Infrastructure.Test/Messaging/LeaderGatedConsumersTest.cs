using System.Diagnostics.Metrics;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Shells.Net.Leadership;
using Unimar.Shells.Net.Leadership.SqlServer;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Infrastructure.Messaging;

namespace Unimar.Xms.Infrastructure.Test.Messaging;

/// <summary>El consumo por líder (D-036): quién arranca el consumidor, cuándo y qué pasa sin Kafka.</summary>
public sealed class LeaderGatedConsumersTest
{
    private sealed class CountingLock(bool free) : ILeaderLock
    {
        public int Attempts => Volatile.Read(ref _attempts);

        private int _attempts;

        public ValueTask<ILeaderLease?> TryAcquireAsync(string resource, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _attempts);
            return ValueTask.FromResult<ILeaderLease?>(free ? new Lease() : null);
        }
    }

    private sealed class Lease : ILeaderLease
    {
        public ValueTask<bool> IsHeldAsync(CancellationToken cancellationToken) => ValueTask.FromResult(true);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeService : IHostedService, IDisposable
    {
        public int Started { get; private set; }

        public int Stopped { get; private set; }

        public bool Disposed { get; private set; }

        public bool StopHangs { get; init; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            Started++;
            return Task.CompletedTask;
        }

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            Stopped++;
            if (StopHangs)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
        }

        public void Dispose() => Disposed = true;
    }

    private static ServiceProvider Provider(string? kafka, CountingLock gate)
    {
        var configuration = new ConfigurationBuilder()
            .AddConfiguration(TestHost.Config(withDatabase: true, ecoEnabled: true, kafka: kafka))
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Messaging:Kafka:SecurityProtocol"] = "Plaintext",
                ["Messaging:Kafka:AllowPlaintext"] = "true",
            })
            .Build();
        var services = TestHost.Services(configuration);
        services.AddSingleton<ILeaderLock>(gate);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Sin_Kafka_no_hay_eleccion_ni_candado_y_el_comportamiento_sigue_inerte()
    {
        var gate = new CountingLock(free: true);
        await using var provider = Provider(kafka: null, gate);
        var host = provider.GetServices<IHostedService>().Single(s => s is LeaderGatedConsumers);

        await host.StartAsync(CancellationToken.None);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        await host.StopAsync(CancellationToken.None);

        gate.Attempts.Should().Be(0);
    }

    [Fact]
    public async Task Con_Kafka_el_adaptador_encendido_compite_por_su_candado_y_si_esta_ocupado_no_arranca_ningun_consumidor()
    {
        var gate = new CountingLock(free: false);
        await using var provider = Provider("localhost:9092", gate);
        var host = provider.GetServices<IHostedService>().Single(s => s is LeaderGatedConsumers);

        await host.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => gate.Attempts >= 1);
        await host.StopAsync(CancellationToken.None);

        gate.Attempts.Should().BeGreaterThanOrEqualTo(1);
        provider.GetServices<IHostedService>().OfType<LeaderGatedConsumers>().Single().IsHeld(TestHost.Eco).Should().BeFalse();
    }

    [Fact]
    public async Task El_host_ya_no_registra_el_anfitrion_de_consumo_del_bloque_sino_el_gobernado_por_el_candado()
    {
        await using var provider = Provider("localhost:9092", new CountingLock(free: false));

        var hosted = provider.GetServices<IHostedService>().Select(s => s.GetType()).ToList();

        hosted.Should().NotContain(typeof(KafkaConsumerHost));
        hosted.Should().ContainSingle(t => t == typeof(LeaderGatedConsumers));
        provider.GetRequiredService<ILeaderLock>().Should().BeOfType<CountingLock>();
    }

    [Fact]
    public void Sin_reemplazo_el_candado_es_el_de_SQL_Server()
    {
        using var provider = TestHost.Services(TestHost.Config(withDatabase: true, ecoEnabled: true, kafka: "localhost:9092")).BuildServiceProvider();

        provider.GetRequiredService<ILeaderLock>().Should().BeOfType<SqlServerLeaderLock>();
    }

    [Fact]
    public void Cada_adaptador_consume_solo_su_grupo()
    {
        var runtime = new AdapterRuntime(new AdapterRegistry(AdapterCatalog.Registrations), [new FakeModule(TestHost.Eco)], new ServiceCollection().BuildServiceProvider());
        var binding = runtime.Resolve(TestHost.Eco).Value;

        var registry = XmsMessaging.SubscriptionsOf(binding);

        registry.Subscriptions.Select(s => s.Group).Distinct().Should().ContainSingle().Which.Should().Be("xms-eco-tst-00");
        registry.Subscriptions.Should().ContainSingle("un solo contrato de entrada: ServiceOrderSent (D-055)");
    }

    [Fact]
    public async Task El_trabajo_del_lider_arranca_un_servicio_nuevo_por_mandato_y_lo_para_y_libera_al_ceder()
    {
        var created = new List<FakeService>();
        var work = new HostedServiceLeaderWork(() =>
        {
            var service = new FakeService();
            created.Add(service);
            return service;
        }, NullLogger<HostedServiceLeaderWork>.Instance);

        await work.OnElectedAsync(CancellationToken.None);
        await work.OnDemotedAsync(CancellationToken.None);
        await work.OnDemotedAsync(CancellationToken.None);
        await work.OnElectedAsync(CancellationToken.None);

        created.Should().HaveCount(2, "un servicio parado no se reinicia");
        created[0].Should().Match<FakeService>(s => s.Started == 1 && s.Stopped == 1 && s.Disposed);
        created[1].Should().Match<FakeService>(s => s.Started == 1 && s.Stopped == 0);
    }

    [Fact]
    public async Task Ceder_sin_haber_arrancado_no_hace_nada()
    {
        var work = new HostedServiceLeaderWork(() => new FakeService(), NullLogger<HostedServiceLeaderWork>.Instance);

        var act = async () => await work.OnDemotedAsync(CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Un_consumidor_que_no_para_a_tiempo_no_retiene_la_cesion_mas_alla_del_plazo()
    {
        var service = new FakeService { StopHangs = true };
        var work = new HostedServiceLeaderWork(() => service, NullLogger<HostedServiceLeaderWork>.Instance);
        await work.OnElectedAsync(CancellationToken.None);
        using var abort = new CancellationTokenSource();

        var demote = work.OnDemotedAsync(abort.Token).AsTask();
        await abort.CancelAsync();
        await demote.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        service.Disposed.Should().BeTrue();
    }

    [Fact]
    public void Las_opciones_de_la_eleccion_conservan_el_recurso_y_los_tiempos_de_D_036()
    {
        var options = LeaderElectionFactory.OptionsOf(TestHost.Eco, new LeaderSettings());

        options.Resource.Should().Be("xms:leader:ECO-TST-00");
        options.AcquireInterval.Should().Be(TimeSpan.FromSeconds(10));
        options.HeartbeatInterval.Should().Be(TimeSpan.FromSeconds(2));
        options.HeartbeatTimeout.Should().Be(TimeSpan.FromSeconds(2));
        options.TakeoverDelay.Should().Be(TimeSpan.FromSeconds(4));
        options.DemotionTimeout.Should().Be(TimeSpan.FromSeconds(15));
        options.Problem().Should().BeNull();
    }

    [Fact]
    public void Los_tiempos_configurados_por_adaptador_llegan_a_la_eleccion()
    {
        var settings = new LeaderSettings { AcquireInterval = TimeSpan.FromSeconds(3), HeartbeatInterval = TimeSpan.FromSeconds(1), HeartbeatTimeout = TimeSpan.FromSeconds(5) };

        var options = LeaderElectionFactory.OptionsOf(TestHost.Eco, settings);

        options.AcquireInterval.Should().Be(TimeSpan.FromSeconds(3));
        options.TakeoverDelay.Should().Be(TimeSpan.FromSeconds(6));
    }

    [Fact]
    public async Task Al_parar_el_host_cada_eleccion_se_dispone_y_sale_de_la_metrica_leadership_held()
    {
        var gate = new CountingLock(free: false);
        await using var provider = Provider("localhost:9092", gate);
        var host = provider.GetServices<IHostedService>().Single(s => s is LeaderGatedConsumers);
        var resource = AdapterNaming.LeaderResource(TestHost.Eco);

        await host.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => gate.Attempts >= 1);
        Observed(resource).Should().Be(0, "compite y espera: la shell publica 0 para su recurso");
        await host.StopAsync(CancellationToken.None);
        await WaitUntilAsync(() => Observed(resource) is null);

        Observed(resource).Should().BeNull("la elección terminó y se dispuso: sin medida fantasma");
    }

    private static int? Observed(string resource)
    {
        int? value = null;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == LeadershipMetrics.MeterName && instrument.Name == LeadershipMetrics.HeldName)
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
#pragma warning disable S107 // La firma del callback de MeterListener tiene cuatro parámetros.
        listener.SetMeasurementEventCallback<int>((_, measurement, tags, _) =>
        {
            if (tags.ToArray().Any(tag => tag.Key == LeadershipMetrics.ResourceTag && Equals(tag.Value, resource)))
            {
                value = measurement;
            }
        });
#pragma warning restore S107
        listener.Start();
        listener.RecordObservableInstruments();
        return value;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }
}

