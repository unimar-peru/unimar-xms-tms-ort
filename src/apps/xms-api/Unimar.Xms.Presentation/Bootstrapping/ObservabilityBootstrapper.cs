using Microsoft.Extensions.DependencyInjection.Extensions;
using Unimar.Shells.Net.Bootstrapper.Interface;
using Unimar.Xms.Presentation.Observability;

namespace Unimar.Xms.Presentation.Bootstrapping;

/// <summary>Trazas y métricas con OpenTelemetry (ADR-0094, ADR-0096) y el reloj que usa el localizador de transacción.</summary>
public sealed class ObservabilityBootstrapper(
    IServiceCollection services, IConfiguration configuration, IHostEnvironment environment) : IBootstrapper<IServiceCollection>
{
    /// <inheritdoc />
    public IServiceCollection? Result { get; private set; } = services;

    /// <inheritdoc />
    public void Run()
    {
        ArgumentNullException.ThrowIfNull(Result);
        Result.TryAddSingleton(TimeProvider.System);
        Result.AddXmsObservability(configuration, environment);
    }
}
