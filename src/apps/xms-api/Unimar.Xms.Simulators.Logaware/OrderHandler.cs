using System.Text.Json;

namespace Unimar.Xms.Simulators.Logaware;

/// <summary>
/// ORT-06 del simulador: recibe la orden <b>plana</b> del Swagger, aplica el escenario que pide el <c>erpCodigo</c>, la valida contra el
/// esquema (<see cref="OrtContract"/>) y la suma de las cargas repartidas (<see cref="CargoDistribution"/>), y la guarda con upsert por
/// <c>erpCodigo</c>: reenviar la misma clave actualiza y no crea otra orden.
/// </summary>
internal static class OrderHandler
{
    public static async Task<IResult> HandleAsync(SimCall call, CancellationToken cancellationToken)
    {
        if (call.Body is not { ValueKind: JsonValueKind.Object } root)
        {
            return Replies.Error(StatusCodes.Status400BadRequest, "El cuerpo debe ser una orden JSON plana.");
        }

        var erp = Erp(root);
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

        var errors = OrtContract.Check(root, call.Options.CancelRequiresFullOrder);
        if (call.Options.RequireContactMail && !OrtContract.IsCancel(root) && !HasText(root, "contactoMail"))
        {
            errors.Add(ContactMailRequired);
        }

        if (errors.Count == 0)
        {
            errors.AddRange(CargoDistribution.Check(root));
        }

        return errors.Count > 0
            ? Replies.Error(StatusCodes.Status400BadRequest, [.. errors])
            : Apply(scenario, root, call);
    }

    /// <summary>El texto con que LOGAWARE rechazó una orden sin correo de contacto (prueba real del 2026-12-18).</summary>
    public const string ContactMailRequired = "El campo 'Correo de contacto' no tiene un formato válido.";

    private static bool HasText(JsonElement order, string name) =>
        order.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString());

    private static string? Erp(JsonElement order) =>
        order.TryGetProperty("erpCodigo", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static async Task<IResult?> ScenarioFailureAsync(Scenario scenario, SimCall call, CancellationToken cancellationToken)
    {
        var erp = call.Body is { } body ? Erp(body) ?? string.Empty : string.Empty;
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
                // Cita un RUC: la prueba de extremo a extremo comprueba que la línea de movimiento de XMS lo tapa.
                return Replies.Error(StatusCodes.Status200OK, "Dato obligatorio no válido: rechazo de negocio simulado para el RUC 20100412447.");
            default:
                return null;
        }
    }

    private static IResult Apply(Scenario scenario, JsonElement body, SimCall call)
    {
        var state = call.State;
        var erp = body.GetProperty("erpCodigo").GetString()!;
        var cancel = OrtContract.IsCancel(body);
        if (scenario == Scenario.Planned && (cancel || state.Find(erp) is not null))
        {
            return Replies.Error(StatusCodes.Status400BadRequest, "La orden ya está planificada y no admite cambios.");
        }

        if (cancel)
        {
            return state.Cancel(erp) is { } cancelled
                ? Acceptance(cancelled.Number, call.Options.OrtNumberInReply)
                : Replies.Error(StatusCodes.Status400BadRequest, "La orden no existe.");
        }

        var order = state.Upsert(erp);
        return Acceptance(order.Number, call.Options.OrtNumberInReply && scenario != Scenario.AcceptWithoutNumber);
    }

    // El Swagger documenta la aceptación como {"isSuccess": true}; el n.° en data.numero solo si se pide (pregunta abierta a LOGAWARE).
    private static IResult Acceptance(string number, bool withNumber) =>
        withNumber ? Replies.Ok(new { numero = number }) : Replies.Accepted();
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

        await Replies.Error(StatusCodes.Status429TooManyRequests, "Demasiadas llamadas: se excedió el límite simulado.")
            .ExecuteAsync(httpContext).ConfigureAwait(false);
    }
}
