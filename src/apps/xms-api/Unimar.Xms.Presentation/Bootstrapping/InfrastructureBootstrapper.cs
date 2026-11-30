using Unimar.Shells.Net.Bootstrapper.Interface;
using Unimar.Xms.Infrastructure;

namespace Unimar.Xms.Presentation.Bootstrapping;

/// <summary>Capa Infrastructure: circuit breaker, base de XMS, correlación y mensajería Kafka con outbox e inbox.</summary>
public sealed class InfrastructureBootstrapper(IServiceCollection services, IConfiguration configuration) : IBootstrapper<IServiceCollection>
{
    /// <inheritdoc />
    public IServiceCollection? Result { get; private set; } = services;

    /// <inheritdoc />
    public void Run()
    {
        ArgumentNullException.ThrowIfNull(Result);
        Result.AddXmsInfrastructure(configuration);
    }
}
