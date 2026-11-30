using Unimar.Xms.Application.Health;

namespace Unimar.Xms.Presentation.Endpoints.Health;

/// <summary>Sondas de salud de XMS: vida (<c>/health</c>) y disponibilidad (<c>/health/ready</c>).</summary>
public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var group = app.MapGroup("/health").WithTags("Health");

        // Vida: no consulta dependencias, solo dice que el proceso responde. Anónima, igual que en unilog.
        group.MapGet("/", () => TypedResults.Ok(new HealthResponse("ok"))).AllowAnonymous();

        // Disponibilidad (propuesta, CP-03 sin decidir en el estándar): la base de XMS y, si Kafka está configurado, su metadata. NO
        // comprueba a LOGAWARE (para eso está el circuit breaker) ni el estado del líder (un standby sigue «ready»). 503 si falla; el
        // cuerpo dice solo QUÉ dependencia falla, sin detalle.
        group.MapGet("/ready", ReadyAsync).AllowAnonymous();
        return app;
    }

    private static async Task<IResult> ReadyAsync(ReadinessChecker readiness, CancellationToken cancellationToken)
    {
        var verdict = await readiness.CheckAsync(cancellationToken).ConfigureAwait(false);
        return verdict.IsReady
            ? TypedResults.Ok(new HealthResponse("ok"))
            : TypedResults.Json(new ReadinessFailure("unavailable", verdict.Failing), statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}

/// <summary>Cuerpo de las sondas de salud.</summary>
public sealed record HealthResponse(string Status);

/// <summary>Cuerpo del 503 de <c>/health/ready</c>: las dependencias que no responden, solo por nombre.</summary>
public sealed record ReadinessFailure(string Status, IReadOnlyList<string> Failing);
