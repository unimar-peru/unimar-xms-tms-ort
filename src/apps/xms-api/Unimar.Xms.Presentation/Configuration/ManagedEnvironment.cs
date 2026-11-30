namespace Unimar.Xms.Presentation.Configuration;

/// <summary>
/// Los tres ambientes de XMS (<c>ASPNETCORE_ENVIRONMENT</c>): <c>Development</c>, <c>Uat</c> y <c>Production</c>. Los dos últimos son
/// «gestionados»: fuera de la estación de trabajo, con secretos reales y sin simuladores (<see cref="ManagedEnvironmentGuard"/>).
/// </summary>
public static class ManagedEnvironment
{
    /// <summary>Nombre del ambiente de aceptación de usuario.</summary>
    public const string Uat = "Uat";

    /// <summary>Si el ambiente es <c>Uat</c> o <c>Production</c> (sin distinguir mayúsculas).</summary>
    public static bool IsManaged(IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return environment.IsEnvironment(Uat) || environment.IsProduction();
    }
}
