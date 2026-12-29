using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Unimar.Shells.Net.Leadership;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Infrastructure.Messaging;

/// <summary>
/// Servicio hospedado que reemplaza al anfitrión de consumo del bloque (D-036): por cada adaptador encendido corre una
/// <see cref="LeaderElection"/> de la shell <c>Unimar.Shells.Net.Leadership</c> (D-046) y SOLO el líder tiene su consumidor Kafka. Se registra tras <see cref="HandlerTimeoutGuard"/> y
/// <see cref="AdapterRegistrationGuard"/>, que corren antes y fallan el arranque si algo es incoherente. Sin Kafka (<c>BootstrapServers</c>)
/// queda inerte, como el anfitrión del bloque, y no toma ningún candado.
/// </summary>
internal sealed class LeaderGatedConsumers(IOptions<KafkaOptions> kafka, LeaderElectionFactory elections, ILogger<LeaderGatedConsumers> logger)
    : BackgroundService
{
    private readonly ConcurrentDictionary<string, ILeaderStatus> _statuses = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!kafka.Value.IsEnabled)
        {
            logger.LogInformation("Kafka apagado (sin Messaging:Kafka:BootstrapServers): no hay elección de líder ni consumo; el adaptador queda inerte.");
            return;
        }

        // D-011: además de un candado por adaptador, uno para la proyección de lugares de MDM.
        var running = elections.ForEnabledAdapters().Append(elections.ForLocations()).Select(election => RunAsync(election, stoppingToken)).ToList();
        await Task.WhenAll(running).ConfigureAwait(false);
    }

    /// <summary>
    /// Si este proceso tiene hoy el candado del adaptador (lo que publica la shell como <c>leadership.held</c>, D-046); falso si no compite.
    /// Existe para las pruebas y el diagnóstico: el indicador operativo es la métrica de la shell.
    /// </summary>
    internal bool IsHeld(AdapterCode adapter)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        return _statuses.TryGetValue(AdapterNaming.LeaderResource(adapter), out var status) && status.HoldsLock;
    }

    /// <summary>Corre la elección y, al terminar su mandato, la dispone: la elección sale de la métrica <c>leadership.held</c> sin fuga (D-046, G-015).</summary>
    private async Task RunAsync(LeaderElection election, CancellationToken stoppingToken)
    {
        _statuses[election.Status.Resource] = election.Status;
        try
        {
            await election.RunAsync(stoppingToken).ConfigureAwait(false);
        }
        finally
        {
            election.Dispose();
        }
    }
}

/// <summary>Arma la elección de cada adaptador encendido: su candado, su consumidor Kafka propio (con solo SU grupo) y su estado.</summary>
internal sealed class LeaderElectionFactory(IServiceProvider services)
{
    public IReadOnlyList<LeaderElection> ForEnabledAdapters()
    {
        var runtime = services.GetRequiredService<AdapterRuntime>();
        return [.. runtime.RequireEnabled(services.GetRequiredService<AdapterSettingsCatalog>()).Select(binding => Create(binding))];
    }

    /// <summary>
    /// D-011: la elección de la proyección de lugares de MDM, con su propio candado y los tiempos por omisión: solo el líder consume
    /// <c>mdm.party.state</c> (como los adaptadores, D-036).
    /// </summary>
    public LeaderElection ForLocations()
    {
        var loggers = services.GetRequiredService<ILoggerFactory>();
        var work = new HostedServiceLeaderWork(
            () => ActivatorUtilities.CreateInstance<KafkaConsumerHost>(services, XmsMessaging.LocationSubscriptions()), loggers.CreateLogger<HostedServiceLeaderWork>());
        var settings = new LeaderSettings();
        var options = new LeaderElectionOptions
        {
            Resource = XmsMessaging.LocationLeaderResource,
            AcquireInterval = settings.AcquireInterval,
            HeartbeatInterval = settings.HeartbeatInterval,
            HeartbeatTimeout = settings.HeartbeatTimeout,
            DemotionTimeout = HostedServiceLeaderWork.StopTimeout,
        };
        return new LeaderElection(options, services.GetRequiredService<ILeaderLock>(), work)
        {
            Time = services.GetRequiredService<TimeProvider>(),
            Logger = loggers.CreateLogger("Unimar.Xms.Leadership.MdmLocations"),
        };
    }

    /// <summary>Los valores de la elección de un adaptador: el recurso deriva de su código y los tiempos, de <c>Xms:Adapters:código:Leader</c>.</summary>
    public static LeaderElectionOptions OptionsOf(AdapterCode adapter, LeaderSettings settings) => new()
    {
        Resource = AdapterNaming.LeaderResource(adapter),
        AcquireInterval = settings.AcquireInterval,
        HeartbeatInterval = settings.HeartbeatInterval,
        HeartbeatTimeout = settings.HeartbeatTimeout,
        DemotionTimeout = HostedServiceLeaderWork.StopTimeout,
    };

    private LeaderElection Create(AdapterBinding binding)
    {
        var adapter = binding.Registration.Code;
        var loggers = services.GetRequiredService<ILoggerFactory>();
        var work = new HostedServiceLeaderWork(() => ConsumerOf(binding), loggers.CreateLogger<HostedServiceLeaderWork>());
        var options = OptionsOf(adapter, services.GetRequiredService<AdapterSettingsCatalog>().For(adapter).Leader);
        var election = new LeaderElection(options, services.GetRequiredService<ILeaderLock>(), work)
        {
            Time = services.GetRequiredService<TimeProvider>(),
            Logger = loggers.CreateLogger($"Unimar.Xms.Leadership.{adapter}"),
        };
        return election;
    }

    // Un adaptador con cupo de llamadas (su clave es el código) no recibe una orden hasta que quepa en él.
    private IHostedService ConsumerOf(AdapterBinding binding)
    {
        var (adapter, subscriptions) = (binding.Registration.Code, XmsMessaging.SubscriptionsOf(binding));
        return services.GetKeyedService<CallQuota>(adapter.Value) is { } quota
            ? new QuotaGatedConsumerHost(services, subscriptions, (adapter, quota))
            : ActivatorUtilities.CreateInstance<KafkaConsumerHost>(services, subscriptions);
    }
}

/// <summary>
/// El trabajo del líder es un servicio hospedado nuevo por cada mandato (un <see cref="BackgroundService"/> parado no se reinicia): se crea y
/// arranca al ser elegido y se para, con el plazo de la elección, al perder el candado.
/// </summary>
internal sealed class HostedServiceLeaderWork(Func<IHostedService> create, ILogger<HostedServiceLeaderWork> logger) : ILeaderWork
{
    /// <summary>Plazo de la parada del consumidor (lo da la elección como <c>DemotionTimeout</c>): lo que se espera a que termine la orden que tuviera en vuelo.</summary>
    public static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(15);

    private readonly object _gate = new();
    private IHostedService? _current;

    public async ValueTask OnElectedAsync(CancellationToken cancellationToken)
    {
        var service = create();
        lock (_gate)
        {
            _current = service;
        }

        await service.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask OnDemotedAsync(CancellationToken cancellationToken)
    {
        IHostedService? service;
        lock (_gate)
        {
            service = _current;
            _current = null;
        }

        if (service is null)
        {
            return;
        }

        try
        {
            await service.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            logger.LogWarning(ex, "El consumidor no paró en {Timeout}; se sigue sin esperarlo (el inbox absorbe una orden repetida).", StopTimeout);
        }
        finally
        {
            (service as IDisposable)?.Dispose();
        }
    }
}
