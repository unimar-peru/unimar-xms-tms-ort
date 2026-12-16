using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Pipeline;

namespace Unimar.Xms.Infrastructure.Test;

public sealed class DependencyInjectionTest
{
    [Fact]
    public void Sin_cadena_de_conexion_y_sin_adaptadores_encendidos_quedan_el_circuit_breaker_y_puertos_que_fallan_con_el_motivo()
    {
        var services = TestHost.Services(TestHost.Config(withDatabase: false, ecoEnabled: false));
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        using var scope = provider.CreateScope();

        provider.GetRequiredService<IKeyedCircuitBreaker>().Should().BeOfType<PollyKeyedCircuitBreaker>("el breaker es el de la shell Resilience (D-045)");
        FluentActions.Invoking(() => scope.ServiceProvider.GetRequiredService<ICorrelationStore>().Add(null!))
            .Should().Throw<InvalidOperationException>().WithMessage("*ConnectionStrings:Xms*");
        FluentActions.Invoking(() => scope.ServiceProvider.GetRequiredService<IResultPublisher>().Stage(null!, null!))
            .Should().Throw<InvalidOperationException>().WithMessage("*ConnectionStrings:Xms*");
    }

    [Fact]
    public async Task Los_puertos_sin_base_fallan_al_consultar_y_al_guardar()
    {
        using var provider = TestHost.Services(TestHost.Config(withDatabase: false, ecoEnabled: false)).BuildServiceProvider();
        using var scope = provider.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<ICorrelationStore>();

        await FluentActions.Awaiting(() => store.SaveChangesAsync(CancellationToken.None)).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Awaiting(() => store.FindAsync(TestHost.Eco, Unimar.Xms.Domain.Orders.OrderId.Create("X").Value, CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public void Con_un_adaptador_encendido_y_sin_base_el_arranque_falla_con_el_motivo()
    {
        FluentActions.Invoking(() => new ServiceCollection().AddXmsInfrastructure(TestHost.Config(withDatabase: false, ecoEnabled: true)))
            .Should().Throw<InvalidOperationException>().WithMessage("*ConnectionStrings:Xms*ECO-TST-00*");
    }

    [Fact]
    public void Con_base_se_registran_el_almacen_de_correlacion_y_la_mensajeria()
    {
        var services = new ServiceCollection();

        services.AddXmsInfrastructure(TestHost.Config(withDatabase: true, ecoEnabled: false));

        services.Should().Contain(d => d.ServiceType == typeof(ICorrelationStore));
        services.Should().Contain(d => d.ServiceType == typeof(IStaleOrderReader));
        services.Should().Contain(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService) && d.ImplementationType == typeof(Unimar.Xms.Infrastructure.Messaging.StaleOrderWatchdog));
        services.Should().Contain(d => d.ServiceType == typeof(Unimar.Shells.Net.Messaging.IIntegrationEventPublisher) || d.ServiceType.Name.Contains("Outbox", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Sin_base_el_lector_de_ordenes_huerfanas_falla_con_el_motivo_y_no_hay_vigilante()
    {
        var services = TestHost.Services(TestHost.Config(withDatabase: false, ecoEnabled: false));
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        await FluentActions.Awaiting(() => scope.ServiceProvider.GetRequiredService<IStaleOrderReader>()
                .FindAsync(new StaleOrderQuery(TestHost.Eco, TimeSpan.FromMinutes(1), 1), CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*ConnectionStrings:Xms*");
        services.Should().NotContain(d => d.ImplementationType == typeof(Unimar.Xms.Infrastructure.Messaging.StaleOrderWatchdog));
    }

    [Fact]
    public async Task Sin_base_las_tablas_de_homologacion_fallan_con_el_motivo_al_consultar()
    {
        using var provider = TestHost.Services(TestHost.Config(withDatabase: false, ecoEnabled: false)).BuildServiceProvider();

        await FluentActions.Awaiting(() => provider.GetRequiredService<IEquivalenceCatalog>().ResolveAsync(TestHost.Eco, [], CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*ConnectionStrings:Xms*equivalencia*");
        await FluentActions.Awaiting(() => provider.GetRequiredService<ILocationDirectory>().ResolveAsync([], CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*ConnectionStrings:Xms*lugares*");
        var query = new PartyMappingQuery(new PartyMappingRoute(TestHost.Eco, "SIL", "LOGAWARE"), PartyKind.Customer, new PartyKey(PartyKeyType.SilCode, "CLI-0001"));
        await FluentActions.Awaiting(() => provider.GetRequiredService<IPartyMappings>().ResolveAsync(query, CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*ConnectionStrings:Xms*cliente*transportista*");
    }

    [Fact]
    public void Con_base_las_tablas_de_homologacion_se_registran_como_singleton_porque_los_modulos_de_adaptador_lo_son()
    {
        var services = new ServiceCollection();

        services.AddXmsInfrastructure(TestHost.Config(withDatabase: true, ecoEnabled: false));

        services.Single(d => d.ServiceType == typeof(IEquivalenceCatalog)).Lifetime.Should().Be(ServiceLifetime.Singleton);
        services.Single(d => d.ServiceType == typeof(ILocationDirectory)).Lifetime.Should().Be(ServiceLifetime.Singleton);
        services.Single(d => d.ServiceType == typeof(IPartyMappings)).Lifetime.Should().Be(ServiceLifetime.Singleton);
    }
}
