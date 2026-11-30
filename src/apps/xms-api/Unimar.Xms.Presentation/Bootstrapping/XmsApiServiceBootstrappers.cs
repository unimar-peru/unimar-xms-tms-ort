using Unimar.Shells.Net.Bootstrapper.Impl;
using Unimar.Shells.Net.Bootstrapper.Interface;

namespace Unimar.Xms.Presentation.Bootstrapping;

/// <summary>
/// Composición de la API como bloques <see cref="IBootstrapper{T}"/> ordenados (ADR-0171). El orden importa: la guarda de Uat y Production va primero (falla antes de construir nada); los puertos de
/// Application los completa Infrastructure; los módulos de adaptador van antes de Infrastructure, que arma las suscripciones, y la observabilidad es transversal.
/// </summary>
public static class XmsApiServiceBootstrappers
{
    /// <summary>Los bloques, en el orden en que se ejecutan.</summary>
    public static IReadOnlyList<IBootstrapper<IServiceCollection>> Create(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        return
        [
            new ManagedEnvironmentBootstrapper(services, configuration, environment),
            new TransportSecurityBootstrapper(services),
            new ProblemDetailsBootstrapper(services),
            new ApplicationBootstrapper(services, configuration),
            new AdaptersBootstrapper(services, configuration),
            new InfrastructureBootstrapper(services, configuration),
            new ObservabilityBootstrapper(services, configuration, environment),
        ];
    }

    /// <summary>Ejecuta los bloques sobre <paramref name="services"/>.</summary>
    public static IServiceCollection AddXmsApiServiceBootstrappers(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var composite = new CompositeBootstrapper();
        foreach (var bootstrapper in Create(services, configuration, environment))
        {
            composite.Add(bootstrapper);
        }

        composite.Run();
        return services;
    }
}
