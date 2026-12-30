using System.Globalization;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Correlation;

namespace Unimar.Xms.Presentation.Endpoints.Tms;

/// <summary>
/// La anulación síncrona en el TMS que pide SIL (ADR-0304 D8, D-058): <c>POST /api/v1/tms/order-cancellations</c> con
/// <c>Idempotency-Key</c>. Contrato: <c>docs/02-diseno/openapi-anulacion-tms-xms-001.yaml</c> 1.2.0.
/// </summary>
public static class OrderCancellationEndpoints
{
    /// <summary>Ruta del endpoint.</summary>
    public const string Path = "/api/v1/tms/order-cancellations";

    /// <summary>Cabecera de la clave de idempotencia.</summary>
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    /// <summary>El evento de cancelación de ORT-06 que pide SIL.</summary>
    public const string CancelAction = "C";

    /// <summary>Registra el endpoint.</summary>
    public static IEndpointRouteBuilder MapOrderCancellationEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapPost(Path, CancelAsync).WithTags("TMS").RequireAuthorization(Security.ServiceAuthentication.TmsOrderCancelPolicy);
        return app;
    }

    private static async Task<IResult> CancelAsync([AsParameters] CancellationEndpointRequest request, HttpContext context)
    {
        var (key, body) = (request.Key, request.Body);
        var cancellationToken = context.RequestAborted;
        if (Invalid(key, body) is { } problem)
        {
            return TypedResults.Problem(problem, statusCode: StatusCodes.Status400BadRequest, title: "Petición de anulación mal formada");
        }

        // ADR-0308 D5.5: el resultado se guarda con el cliente que lo pidió; la política ya garantizó que hay un único azp.
        var caller = Security.ServiceCallerHandler.CallerOf(context.User)!;
        var command = new CancellationCommand(key!, body!.DispatchId!.Value) { Caller = caller, SenderEmail = body.SenderEmail };
        var result = await request.Cancellation.CancelAsync(command, cancellationToken).ConfigureAwait(false);
        request.Audit.Called(context.User, key!, result);
        return result switch
        {
            CancellationResult.Accepted accepted => TypedResults.Ok(new CancellationReply("ACCEPTED", accepted.ExternalReference, null, null)),
            CancellationResult.Rejected rejected => TypedResults.Json(
                new CancellationReply("REJECTED", null, rejected.ReasonCode, rejected.Reason), statusCode: StatusCodes.Status422UnprocessableEntity),
            CancellationResult.Conflict conflict => TypedResults.Problem(conflict.Reason, statusCode: StatusCodes.Status409Conflict, title: "Envío no anulable"),
            CancellationResult.Unavailable unavailable => Unavailable(request.Settings, unavailable),
            _ => throw new InvalidOperationException("Desenlace de anulación desconocido."),
        };
    }

    // ADR-0304 D8.4: 503 con Retry-After = lo que dura abierto el circuito del adaptador o lo que falta para que haya cupo, y un texto amigable.
    private static IResult Unavailable(AdapterSettingsCatalog settings, CancellationResult.Unavailable unavailable)
    {
        if (unavailable.QuotaIn is { } quotaIn)
        {
            var minutes = Math.Max(1, (int)Math.Ceiling(quotaIn.TotalMinutes));
            return new RetryAfterResult(
                TypedResults.Problem(
                    $"Se alcanzó el límite de llamadas al TMS. La anulación no se envió: intenta de nuevo en {minutes} min.",
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "Sin cupo de llamadas al TMS"),
                Math.Max(1, (int)Math.Ceiling(quotaIn.TotalSeconds)));
        }

        var seconds = Math.Max(1, (int)Math.Ceiling(settings.For(unavailable.Adapter).CircuitBreaker.BreakDuration.TotalSeconds));
        return new RetryAfterResult(
            TypedResults.Problem("El TMS no responde en este momento. Intenta de nuevo en unos segundos.", statusCode: StatusCodes.Status503ServiceUnavailable, title: "TMS no disponible"),
            seconds);
    }

    private static string? Invalid(string? key, CancellationBody? body)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > CancellationRecord.KeyMaxLength)
        {
            return $"Falta la cabecera {IdempotencyKeyHeader} o excede {CancellationRecord.KeyMaxLength} caracteres.";
        }

        if (body?.DispatchId is not { } dispatch || dispatch == Guid.Empty)
        {
            return "Falta dispatchId.";
        }

        if (!Guid.TryParse(key, out var keyId) || keyId != dispatch)
        {
            return $"La cabecera {IdempotencyKeyHeader} debe ser el dispatchId del cuerpo.";
        }

        if (string.IsNullOrWhiteSpace(body.ServiceOrderCode))
        {
            return "Falta serviceOrderCode.";
        }

        return string.Equals(body.Action, CancelAction, StringComparison.Ordinal) ? null : $"action debe ser «{CancelAction}».";
    }

    /// <summary>
    /// El cuerpo que envía SIL; <c>serviceRequestCode</c> y <c>requestedBy</c> solo son traza y no se guardan. <c>senderEmail</c>, el correo de
    /// quien anula, es opcional y un dato personal: pasa al adaptador y no se guarda ni se registra.
    /// </summary>
    public sealed record CancellationBody(
        [property: JsonPropertyName("dispatchId")] Guid? DispatchId,
        [property: JsonPropertyName("serviceOrderCode")] string? ServiceOrderCode,
        [property: JsonPropertyName("action")] string? Action)
    {
        /// <summary>Correo registrado de quien anula; uno que no es válido se trata como ausente.</summary>
        [JsonPropertyName("senderEmail")]
        public string? SenderEmail { get; init; }
    }

    /// <summary>La respuesta 200 o 422.</summary>
    public sealed record CancellationReply(
        [property: JsonPropertyName("outcome")] string Outcome,
        [property: JsonPropertyName("externalReference")] string? ExternalReference,
        [property: JsonPropertyName("reasonCode")] string? ReasonCode,
        [property: JsonPropertyName("reason")] string? Reason);

    private sealed class RetryAfterResult(IResult inner, int seconds) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);
            httpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
            return inner.ExecuteAsync(httpContext);
        }
    }
}

/// <summary>Lo que el endpoint lee de la petición y del contenedor.</summary>
public sealed class CancellationEndpointRequest
{
    /// <summary>La cabecera <c>Idempotency-Key</c>.</summary>
    [FromHeader(Name = OrderCancellationEndpoints.IdempotencyKeyHeader)]
    public string? Key { get; init; }

    /// <summary>El cuerpo; ilegible o ausente, <c>400</c>.</summary>
    [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)]
    public OrderCancellationEndpoints.CancellationBody? Body { get; init; }

    /// <summary>El caso de uso.</summary>
    [FromServices]
    public OrderCancellation Cancellation { get; init; } = null!;

    /// <summary>La configuración de los adaptadores (el <c>Retry-After</c>).</summary>
    [FromServices]
    public AdapterSettingsCatalog Settings { get; init; } = null!;

    /// <summary>El asiento de la llamada (ADR-0308 D7.2).</summary>
    [FromServices]
    public Security.CancellationAudit Audit { get; init; } = null!;
}
