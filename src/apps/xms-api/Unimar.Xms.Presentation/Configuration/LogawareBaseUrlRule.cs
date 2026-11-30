namespace Unimar.Xms.Presentation.Configuration;

/// <summary>
/// Regla única: ¿la URL base de LOGAWARE apunta a la propia máquina o a un simulador? En <c>Uat</c> y <c>Production</c> eso es un error de
/// despliegue (las órdenes irían a un doble, no al tercero).
/// </summary>
public static class LogawareBaseUrlRule
{
    private static readonly string[] SimulatorMarkers = ["simulador", "simulator", "mock", "fake"];

    /// <summary>Verdadero si la URL es loopback, <c>*.localhost</c>, <c>host.docker.internal</c>, no enrutable (<c>0.0.0.0</c>) o su host nombra un simulador.</summary>
    public static bool PointsToLocalOrSimulator(string? baseUrl)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var host = uri.Host;
        return uri.IsLoopback
            || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("host.docker.internal", StringComparison.OrdinalIgnoreCase)
            || host is "0.0.0.0" or "[::]"
            || SimulatorMarkers.Any(marker => host.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }
}
