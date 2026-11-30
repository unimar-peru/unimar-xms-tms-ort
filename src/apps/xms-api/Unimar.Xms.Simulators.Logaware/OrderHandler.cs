using System.Text.Json;

namespace Unimar.Xms.Simulators.Logaware;

/// <summary>
/// ORT-06 del simulador: valida contra el PDF v3 (<see cref="OrtContract"/>), aplica el escenario que pide el <c>erpCodigo</c> y
/// guarda la orden con upsert por <c>erpCodigo</c>: reenviar la misma clave actualiza y no crea otra orden.
/// </summary>
internal static class OrderHandler
{
    public static async Task<IResult> HandleAsync(SimCall call, CancellationToken cancellationToken)
    {
        if (call.Body is not { ValueKind: JsonValueKind.Object } root
            || !root.TryGetProperty("cabecera", out var headers)
            || headers.ValueKind != JsonValueKind.Array
            || headers.GetArrayLength() == 0)
        {
            return Replies.Error(StatusCodes.Status400BadRequest, "cabecera: debe traer al menos un elemento.");
        }

        var header = headers[0];
        var erp = header.TryGetProperty("erpCodigo", out var value) ? value.GetString() : null;
        var scenario = Scenarios.Of(erp);
        if (erp is not null)
        {
            call.State.RecordCall(erp, root.GetRawText());
            if (call.Options.OnOrderReceived is { } onReceived)
            {
                await onReceived(erp, cancellationToken).ConfigureAwait(false);
            }
        }

        var failure = await ScenarioFailureAsync(scenario, call, cancellationToken).ConfigureAwait(false);
        if (failure is not null)
        {
            return failure;
        }

        var errors = OrtContract.Check(header);
        return errors.Count > 0
            ? Replies.Error(StatusCodes.Status400BadRequest, [.. errors])
            : Apply(scenario, header, call.State);
    }

    private static async Task<IResult?> ScenarioFailureAsync(Scenario scenario, SimCall call, CancellationToken cancellationToken)
    {
        var erp = call.Body?.GetProperty("cabecera")[0].GetProperty("erpCodigo").GetString() ?? string.Empty;
        switch (scenario)
        {
            case Scenario.Unauthorized:
                return Auth.Denied(call.Options);
            case Scenario.ServerError when !call.State.IsRecovered(erp):
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            case Scenario.ServerErrorOnce when call.State.Attempt(erp) == 1:
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            case Scenario.RateLimited when call.State.Attempt(erp) == 1:
                call.State.RecordRateLimited();
                return new TooManyRequestsResult(call.Options, call.State.UtcNow);
            case Scenario.Timeout:
                await Task.Delay(call.Options.TimeoutDelay, cancellationToken).ConfigureAwait(false);
                return null;
            case Scenario.Late:
                await Task.Delay(call.Options.LateDelay, cancellationToken).ConfigureAwait(false);
                return null;
            case Scenario.Garbage:
                return Results.Text("<html>no es JSON</html>", "text/html");
            case Scenario.Reject:
                return Results.Json(new { resultado = false, errores = new[] { "Dato obligatorio no válido: rechazo de negocio simulado." } });
            default:
                return null;
        }
    }

    private static IResult Apply(Scenario scenario, JsonElement header, SimulatorState state)
    {
        var erp = header.GetProperty("erpCodigo").GetString()!;
        var cancel = OrtContract.IsCancel(header);
        if (scenario == Scenario.Planned && (cancel || state.Find(erp) is not null))
        {
            return Replies.Error(StatusCodes.Status400BadRequest, "La orden ya está planificada y no admite cambios.");
        }

        if (cancel)
        {
            return state.Cancel(erp) is { } cancelled
                ? Results.Json(new { resultado = true, numero = cancelled.Number, errores = Array.Empty<string>() })
                : Replies.Error(StatusCodes.Status400BadRequest, "La orden no existe.");
        }

        var order = state.Upsert(erp);
        return scenario == Scenario.AcceptWithoutNumber
            ? Results.Json(new { resultado = true, errores = Array.Empty<string>() })
            : Results.Json(new { resultado = true, numero = order.Number, errores = Array.Empty<string>() });
    }
}

/// <summary>HTTP 429 con <c>Retry-After</c> en segundos o como fecha HTTP, según el simulador.</summary>
internal sealed class TooManyRequestsResult(SimulatorOptions options, DateTimeOffset now) : IResult
{
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        if (!options.OmitRetryAfter)
        {
            httpContext.Response.Headers.RetryAfter = options.RetryAfterAsDate
                ? (now + options.RetryAfter).ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                : ((int)Math.Ceiling(options.RetryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        await Results.Json(new { resultado = false, errores = new[] { "Demasiadas llamadas: se excedió el límite simulado." } }, statusCode: StatusCodes.Status429TooManyRequests)
            .ExecuteAsync(httpContext).ConfigureAwait(false);
    }
}
