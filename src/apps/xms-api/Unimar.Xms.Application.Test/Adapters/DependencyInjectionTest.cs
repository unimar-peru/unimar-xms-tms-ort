using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Shells.Net.Messaging;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Application.Test.Support;

namespace Unimar.Xms.Application.Test.Adapters;

public sealed class DependencyInjectionTest
{
    private static ServiceCollection NullLogging()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        return services;
    }

    [Fact]
    public void AddXmsApplication_deja_resolubles_la_tuberia_el_caso_de_uso_y_los_manejadores_con_los_puertos_de_infraestructura()
    {
        var services = NullLogging().AddXmsApplication();
        services.AddSingleton<IKeyedCircuitBreaker>(new CountingBreaker());
        services.AddSingleton<ICorrelationStore>(new InMemoryCorrelationStore());
        services.AddSingleton<IShortTransaction>(new InMemoryShortTransaction());
        services.AddSingleton<IResultPublisher>(new RecordingPublisher());
        services.AddSingleton<IStaleOrderReader>(new NoStaleOrders());
        services.AddSingleton<IDispatchStore>(new InMemoryDispatchStore());
        services.AddSingleton<ICancellationStore>(new InMemoryCancellationStore());
        services.AddScoped<ILocationProjectionStore, NoLocations>();
        services.AddSingleton<IAdapterModule>(new TestModule(Samples.Eco, Samples.Components()));
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<OrderProcessor>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<StaleOrderSweeper>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<OrderCancellation>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<DeliveryFailures>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<ServiceOrderSent>>().Should().BeOfType<ServiceOrderSentHandler>();
        provider.GetRequiredService<AdapterRuntime>().Codes.Should().ContainSingle();
    }

    [Fact]
    public void Los_pasos_y_los_comportamientos_se_registran_en_el_orden_de_ejecucion()
    {
        var services = NullLogging().AddXmsApplication();
        services.AddSingleton<IKeyedCircuitBreaker>(new CountingBreaker());
        using var provider = services.BuildServiceProvider();

        provider.GetServices<IPipelineStep>().Select(step => step.Name).Should().Equal("validate", "homologate", "precheck", "translate", "call");
        provider.GetServices<IPipelineBehavior>().Select(behavior => behavior.GetType()).Should()
            .Equal(typeof(TelemetryBehavior), typeof(CircuitBreakerBehavior));
    }

    [Fact]
    public void Registrar_dos_veces_no_duplica_pasos_ni_comportamientos()
    {
        var services = NullLogging().AddXmsApplication().AddXmsApplication();
        using var provider = services.BuildServiceProvider();

        provider.GetServices<IPipelineStep>().Should().HaveCount(5);
    }

    /// <summary>Solo hace falta que exista: la proyección de lugares se prueba en <c>MdmPartyLocationsTest</c>.</summary>
    private sealed class NoLocations : ILocationProjectionStore
    {
        public Task UpsertAsync(IReadOnlyList<ProjectedLocation> locations, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
