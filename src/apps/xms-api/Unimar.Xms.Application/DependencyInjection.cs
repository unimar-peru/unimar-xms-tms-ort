using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Unimar.Shells.Net.Messaging;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Aop;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Health;
using Unimar.Xms.Application.Messaging;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;

namespace Unimar.Xms.Application;

/// <summary>Registro de la capa de aplicación de XMS.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Registra el registro de adaptadores con el catálogo vigente, la tubería con sus pasos y comportamientos, el caso de
    /// uso y los manejadores de SIL. Infrastructure completa los puertos (correlación, outbox); cada
    /// adaptador aporta su <see cref="IAdapterModule"/>. El circuit breaker es el de la shell Resilience.
    /// </summary>
    public static IServiceCollection AddXmsApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(new XmsOptions());
        services.TryAddSingleton<IAdapterRegistry>(_ => new AdapterRegistry(AdapterCatalog.Registrations));
        services.TryAddSingleton(sp => new AdapterSettingsCatalog(sp.GetRequiredService<XmsOptions>()));
        services.TryAddSingleton(sp => new AdapterRuntime(
            sp.GetRequiredService<IAdapterRegistry>(), sp.GetServices<IAdapterModule>(), sp));
        services.TryAddSingleton<IConsumptionScope, ConsumptionScope>();
        services.TryAddSingleton(sp => new ReadinessChecker(sp.GetServices<IReadinessProbe>()));

        // El orden de registro es el orden de ejecución: pasos de dentro hacia la llamada (con aspectos, D-043); comportamientos de afuera hacia adentro.
        services.AddXmsAop();

        // Circuit breaker por adaptador de la shell Resilience (D-045, ADR-0216): clave = código del adaptador, valores de su
        // configuración y solo cuenta como fallo lo que dice AdapterCircuitPolicy. Estado en memoria (ADR-0216 D3, D-036).
        services.AddKeyedCircuitBreaker(countsAsFailure: AdapterCircuitPolicy.CountsAsFailure);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<KeyedCircuitBreakerOptions>, AdapterCircuitOptionsSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPipelineBehavior, TelemetryBehavior>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPipelineBehavior, CircuitBreakerBehavior>());
        services.TryAddSingleton<OrderPipeline>();

        services.TryAddScoped<OrderIntake>();
        services.TryAddScoped(sp => new ReservationStores(sp.GetRequiredService<ICorrelationStore>(), sp.GetRequiredService<IDispatchStore>()));
        services.TryAddScoped<OrderReservation>();
        services.TryAddScoped(sp => new CancellationStores(
            sp.GetRequiredService<IDispatchStore>(), sp.GetRequiredService<ICancellationStore>(), sp.GetRequiredService<ICorrelationStore>()));
        services.TryAddScoped<CancellationRecording>();
        services.TryAddScoped<OrderCancellation>();
        services.TryAddScoped<OutcomeRecorder>();
        services.TryAddScoped<OrderCompletion>();
        services.TryAddScoped<OrderProcessor>();
        services.TryAddSingleton<StaleOrderMonitor>();
        services.TryAddScoped<StaleOrderSweeper>();
        services.TryAddSingleton<DispatchRouting>();
        services.TryAddScoped<AcknowledgementOutbox>();
        services.TryAddScoped<DeliveryFailures>();
        services.TryAddScoped<IIntegrationEventHandler<ServiceOrderSent>, ServiceOrderSentHandler>();
        // D-011: la proyección de lugares de MDM (mdm.party.state), que hasta ahora nada alimentaba.
        services.TryAddScoped<IIntegrationEventHandler<Homologation.MdmPartyState>, Homologation.MdmPartyLocationsHandler>();
        return services;
    }
}
