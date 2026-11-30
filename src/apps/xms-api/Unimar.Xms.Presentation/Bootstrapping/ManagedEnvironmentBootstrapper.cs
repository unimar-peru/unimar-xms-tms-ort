using Unimar.Shells.Net.Bootstrapper.Interface;
using Unimar.Xms.Adapters.Lgw;
using Unimar.Xms.Presentation.Configuration;

namespace Unimar.Xms.Presentation.Bootstrapping;

/// <summary>
/// Primer bloque de la composición: en <c>Uat</c> y <c>Production</c> corre <see cref="ManagedEnvironmentGuard"/> y, si hay problemas,
/// el host no arranca (el mensaje nombra claves, nunca valores). En <c>Development</c> no exige nada.
/// </summary>
public sealed class ManagedEnvironmentBootstrapper(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    : IBootstrapper<IServiceCollection>
{
    /// <inheritdoc />
    public IServiceCollection? Result { get; private set; } = services;

    /// <inheritdoc />
    public void Run()
    {
        ArgumentNullException.ThrowIfNull(Result);
        if (!ManagedEnvironment.IsManaged(environment))
        {
            return;
        }

        var problems = new ManagedEnvironmentGuard(configuration, EnvironmentFileSecretResolver.Default).Problems();
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                $"Configuración incompleta o insegura con ASPNETCORE_ENVIRONMENT={environment.EnvironmentName}: {string.Join(" | ", problems)} "
                + "Los secretos llegan por variables de entorno, nunca por el repositorio (S-43).");
        }
    }
}
