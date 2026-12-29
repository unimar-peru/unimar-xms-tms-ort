using Serilog.Events;

namespace Unimar.Xms.Presentation.Observability;

/// <summary>Nivel de la línea de acceso que escribe <c>UseSerilogRequestLogging</c> (una por petición).</summary>
public static class RequestLogLevels
{
    /// <summary>
    /// Las sondas de salud correctas (<c>/health</c> y <c>/health/ready</c>, sin excepción y con estado menor que 400) van en Debug, como en
    /// el gateway de la suite: llegan cada pocos segundos y taparían el tráfico funcional. Si fallan, o en cualquier otra ruta, se aplica
    /// <paramref name="byDefault"/>.
    /// </summary>
    public static Func<HttpContext, double, Exception?, LogEventLevel> QuietHealthProbes(Func<HttpContext, double, Exception?, LogEventLevel> byDefault)
    {
        ArgumentNullException.ThrowIfNull(byDefault);
        return (context, elapsed, exception) =>
            exception is null
            && context.Response.StatusCode < StatusCodes.Status400BadRequest
            && context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase)
                ? LogEventLevel.Debug
                : byDefault(context, elapsed, exception);
    }
}
