using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Unimar.Shells.Net.Leadership;
using Unimar.Shells.Net.Leadership.SqlServer;
using Unimar.Shells.Net.Messaging;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Shells.Net.Messaging.Outbox.EfCore.SqlServer;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Health;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Messaging;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure.Messaging;

/// <summary>
/// Mensajería de XMS sobre el bloque de la suite (ADR-0254 y ADR-0171; paquete <c>Unimar.Shells.Net.Messaging</c> 0.1.0): el
/// inbox y el relay sobre <see cref="XmsDbContext"/> y un consumidor Kafka POR ADAPTADOR, con grupo propio, orden por clave
/// (id de la orden), reintento en sitio y <c>dlq.&lt;grupo&gt;</c>. Sin <c>Messaging:Kafka:BootstrapServers</c> el consumidor
/// queda inerte y las filas del outbox se quedan <c>Pending</c>.
/// </summary>
public static class XmsMessaging
{
    /// <summary>Sigla de XMS: el <c>source</c> de CloudEvents de lo que XMS produzca (ADR-0249 D6).</summary>
    public const string CloudEventsSource = "xms";

    /// <summary>Identificador del cliente Kafka de XMS.</summary>
    public const string ClientId = "xms-api";

    /// <summary>Medidor y fuente de trazas de la mensajería (<c>xms.kafka.*</c>, <c>xms.outbox.*</c>); el exportador los escucha.</summary>
    public const string MeterName = "Unimar.Xms.Messaging";

    /// <summary>Prefijo de los instrumentos de mensajería de XMS.</summary>
    public const string MetricPrefix = "xms";

    /// <summary>Nombre de aplicación de las conexiones del candado de líder (visible en <c>sys.dm_exec_sessions</c>).</summary>
    public const string LeaderLockApplicationName = "xms-leader";

    /// <summary>Recurso del <c>sp_getapplock</c> que deja UN relay activo por base (ADR-0254 D3.2).</summary>
    public const string OutboxLeadershipResource = "xms.outbox.relay";

    /// <summary>Nombre de aplicación de las conexiones del relay.</summary>
    public const string OutboxRelayApplicationName = "xms-outbox-relay";

    /// <summary>Techo de reintentos en sitio por orden (D-008).</summary>
    public const int InPlaceRetries = 3;

    /// <summary>Clave del acuse: el <c>dispatchId</c> en formato «D» (ADR-0304 D3, D-057).</summary>
    public static string KeyOf(TmsOrderAcknowledgement acknowledgement)
    {
        ArgumentNullException.ThrowIfNull(acknowledgement);
        return acknowledgement.DispatchId.ToString("D");
    }

    /// <summary>Contratos de salida: el acuse de ADR-0304 con sus cuatro <c>ce_type</c>, clave = <c>dispatchId</c> (D-057).</summary>
    public static IntegrationMessageRegistry AddXmsContracts(this IntegrationMessageRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        return registry
            .AddKafka<TmsOrderAccepted>(TmsOrderAcknowledgementContract.AcceptedType, TmsOrderAcknowledgementContract.Topic, KeyOf)
            .AddKafka<TmsOrderRejected>(TmsOrderAcknowledgementContract.RejectedType, TmsOrderAcknowledgementContract.Topic, KeyOf)
            .AddKafka<TmsOrderFailed>(TmsOrderAcknowledgementContract.FailedType, TmsOrderAcknowledgementContract.Topic, KeyOf)
            .AddKafka<TmsOrderCancelled>(TmsOrderAcknowledgementContract.CancelledType, TmsOrderAcknowledgementContract.Topic, KeyOf);
    }

    /// <summary>
    /// Suscripciones: un grupo por adaptador ENCENDIDO (<c>xms-&lt;código&gt;</c>) sobre el topic de evento del expediente de SIL
    /// (<c>ServiceOrderSent</c>, D-055), con orden por clave (el id del expediente). Falla al construirse si la configuración enciende un código sin módulo (el host exige el registro).
    /// </summary>
    public static KafkaSubscriptionRegistry Subscriptions(AdapterRuntime runtime, AdapterSettingsCatalog settings)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(settings);
        var registry = new KafkaSubscriptionRegistry();
        foreach (var binding in runtime.RequireEnabled(settings))
        {
            AddSubscriptions(registry, binding);
        }

        return registry;
    }

    /// <summary>
    /// D-011: la suscripción de la proyección de lugares de MDM, en su propio grupo sin adaptador (<see cref="MdmPartyStateContract.ConsumerGroup"/>),
    /// leída desde el principio para reconstruirla. Como los adaptadores (D-036), la consume solo el líder, con su propio candado
    /// (<see cref="LocationLeaderResource"/>); no entra al registro de los adaptadores.
    /// </summary>
    public static KafkaSubscriptionRegistry LocationSubscriptions() => AddLocationSubscription(new KafkaSubscriptionRegistry());

    /// <summary>Recurso del candado de líder de la proyección de lugares.</summary>
    public const string LocationLeaderResource = "xms.mdm-locations";

    /// <summary>Si el grupo es el de la proyección de lugares, que no deriva de un adaptador.</summary>
    public static bool IsLocationGroup(string group) => string.Equals(group, MdmPartyStateContract.ConsumerGroup, StringComparison.Ordinal);

    private static KafkaSubscriptionRegistry AddLocationSubscription(KafkaSubscriptionRegistry registry) =>
        registry.AddOrderedConsumer<MdmPartyState>(
            MdmPartyStateContract.ConsumerGroup, MdmPartyStateContract.Topic, MdmPartyStateContract.EventType, Confluent.Kafka.AutoOffsetReset.Earliest);

    /// <summary>
    /// Las suscripciones de UN adaptador (su grupo, nada más): lo que consume el líder de ese adaptador (D-036), que tiene su propio
    /// anfitrión de consumo para poder arrancarlo y pararlo sin tocar a los demás.
    /// </summary>
    public static KafkaSubscriptionRegistry SubscriptionsOf(AdapterBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        var registry = new KafkaSubscriptionRegistry();
        AddSubscriptions(registry, binding);
        return registry;
    }

    private static void AddSubscriptions(KafkaSubscriptionRegistry registry, AdapterBinding binding)
    {
        var group = AdapterNaming.ConsumerGroup(binding.Registration.Code);
        registry.AddOrderedConsumer<ServiceOrderSent>(group, ServiceOrderSentContract.Topic, ServiceOrderSentContract.EventType);
    }

    /// <summary>Registra el bloque de mensajería con los contratos, el clasificador y el consumo por adaptador de XMS.</summary>
    public static IServiceCollection AddXmsMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // Lo propio de XMS va ANTES: el bloque lo añade con TryAdd y respeta lo que ya está.
        services.TryAddSingleton(new IntegrationMessageRegistry().AddXmsContracts());
        // El registro del bloque: de él saca el tipo de cada mensaje. Lleva los grupos de los adaptadores y el de la proyección de lugares (D-011).
        services.TryAddSingleton(sp => AddLocationSubscription(Subscriptions(sp.GetRequiredService<AdapterRuntime>(), sp.GetRequiredService<AdapterSettingsCatalog>())));
        services.TryAddSingleton<IMessagingFeature>(XmsMessagingFeature.Instance);
        services.TryAddSingleton<IMessageFailureClassifier, XmsFailureClassifier>();
        // El guardián acuña el localizador que falte con el reloj de la aplicación (TryAdd: respeta el que ya registró Application).
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ConsumptionGuard>();
        // D-057: por fuera, el acuse failed antes de la DLQ; por dentro, el adaptador del grupo y el localizador.
        services.TryAddSingleton<DeadLetterPolicy>();
        services.TryAddSingleton<DeadLetterAcknowledger>();
        services.TryAddSingleton<IKafkaRecordProcessor>(sp => new FailureAcknowledgingProcessor(
            new AdapterGroupRecordProcessor(
                sp.GetRequiredService<KafkaMessageProcessor>(),
                sp.GetRequiredService<ConsumptionGuard>(),
                sp.GetRequiredService<IConsumptionScope>()),
            sp.GetRequiredService<DeadLetterAcknowledger>()));
        services.AddScoped<IResultPublisher, OutboxResultPublisher>();
        services.AddSingleton<IReadinessProbe, KafkaReadinessProbe>();

        // D-027: el inbox de XMS (no el del bloque, que envuelve el manejador en una transacción larga) y las transacciones cortas.
        services.AddScoped<EfShortTransaction>();
        services.AddScoped<IShortTransaction>(sp => sp.GetRequiredService<EfShortTransaction>());
        services.AddScoped<IInboxStore, XmsInboxStore>();
        services.Configure<MessagingTelemetryOptions>(options =>
        {
            options.MeterName = MeterName;
            options.MetricPrefix = MetricPrefix;
            options.ActivitySourceName = MeterName;
        });

        // H-02: antes que todo lo demás, adaptadores encendidos sin Kafka no arrancan (salvo Xms:AllowInertConsumer, solo desarrollo y pruebas).
        services.AddHostedService<KafkaRequiredGuard>();
        // Antes que el consumidor: si la configuración enciende un adaptador sin módulo, el host no arranca.
        services.AddHostedService<AdapterRegistrationGuard>();
        // D-034: el plazo del manejador debe cubrir espera del limitador + plazo HTTP + margen de cada adaptador encendido.
        services.TryAddSingleton(sp => new ProviderCallBudgets(sp.GetServices<IAdapterModule>(), sp.GetRequiredService<AdapterSettingsCatalog>(), sp));
        services.AddHostedService<HandlerTimeoutGuard>();
        services.AddEfCoreOutbox<XmsDbContext>(configuration, options =>
        {
            options.LeadershipResource = OutboxLeadershipResource;
            options.RelayApplicationName = OutboxRelayApplicationName;
        });
        services.AddKafkaMessaging(configuration, options =>
        {
            options.CloudEventsSource = CloudEventsSource;
            options.ClientId = ClientId;
            options.InPlaceRetries = InPlaceRetries;
        });

        // D-036: el consumo es por LÍDER de cada adaptador. Se retira el anfitrión de consumo del bloque (arrancaría en todas las réplicas)
        // y lo sustituye uno propio, que arranca el mismo anfitrión por adaptador solo mientras se tiene el candado. Va DESPUÉS de
        // HandlerTimeoutGuard y AdapterRegistrationGuard, que fallan el arranque antes de que nadie consuma.
        RemoveUngatedConsumerHost(services);
        var connectionString = configuration.GetConnectionString(DependencyInjection.ConnectionStringName);
        services.TryAddSingleton<ILeaderLock>(_ => new SqlServerLeaderLock(connectionString!, LeaderLockApplicationName));
        services.TryAddSingleton<LeaderElectionFactory>();
        services.AddHostedService<LeaderGatedConsumers>();
        return services;
    }

    private static void RemoveUngatedConsumerHost(IServiceCollection services)
    {
        var blockHosts = services.Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(KafkaConsumerHost)).ToList();
        foreach (var descriptor in blockHosts)
        {
            services.Remove(descriptor);
        }
    }
}

/// <summary>
/// Exige al arrancar que los adaptadores encendidos tengan módulo y fila en el registro: resuelve las suscripciones, que
/// validan el registro. Se ejecuta antes que el consumidor Kafka.
/// </summary>
internal sealed class AdapterRegistrationGuard(KafkaSubscriptionRegistry subscriptions) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _ = subscriptions.Subscriptions.Count;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>El almacén transaccional está activo en XMS: SQL Server, con el inbox en la misma transacción que el resultado (ADR-0254 D4.2).</summary>
internal sealed class XmsMessagingFeature : IMessagingFeature
{
    public static readonly XmsMessagingFeature Instance = new();

    public bool IsEnabled => true;

    public string Reason => "SQL Server: inbox, correlación del resultado y outbox de XMS en la misma transacción corta de cierre; la llamada al tercero queda fuera de toda transacción (ADR-0254 D4.2, ADR-0033, D-027)";
}
