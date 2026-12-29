using System.Globalization;
using System.Text.Json;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Application.Orders;

/// <summary>
/// Los movimientos de negocio de una orden (CA-XMS-022): uno por caso, con los códigos que se buscan en Grafana en este orden: la orden de
/// servicio (el «Número ERP»), el expediente, el sistema destino, la ORT si la hay y el id de la orden en SIL. El texto del tercero entra
/// saneado (<see cref="MovementText"/>); el rechazo de XMS solo con <c>código(campo)</c>, porque su mensaje puede citar datos de la orden.
/// </summary>
public static class OrderMovements
{
    private const int MaxListedErrors = 5;

    /// <summary>La orden llegó de SIL y quedó reservada «en curso».</summary>
    public static OrderMovement Received(OrderRequest request, VersionVerdict verdict)
    {
        ArgumentNullException.ThrowIfNull(request);
        var version = VersionOf(request.Receipt.Version);
        return OrderMovement.Of("Orden recibida de SIL", CodesOf(request), verdict == VersionVerdict.Resume ? $"{version}, retomada" : version);
    }

    /// <summary>La versión se descartó sin efecto: vieja o de una orden ya anulada.</summary>
    public static OrderMovement Discarded(OrderRequest request, VersionVerdict verdict)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = verdict == VersionVerdict.Cancelled ? "orden ya anulada" : "versión ya aplicada";
        return OrderMovement.Of("Orden descartada en XMS", CodesOf(request), reason);
    }

    /// <summary>El desenlace registrado: aceptada o rechazada, por quién.</summary>
    public static OrderMovement Completed(OrderRequest request, IOrderOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(outcome);
        var provider = AdapterCatalog.ProviderNameOf(request.Adapter);
        return outcome switch
        {
            OrderAccepted accepted => OrderMovement.Of(
                $"Orden aceptada por {provider}", CodesOf(request, accepted.OrtNumber), accepted.OrtNumber is null ? "sin número de ORT" : null),
            OrderRejected { Origin: RejectionOrigin.Provider } rejected => OrderMovement.Of(
                $"Orden rechazada por {provider}", CodesOf(request), ProviderReason(rejected.Code, rejected.Errors.Select(error => error.Message))),
            OrderRejected rejected => OrderMovement.Of("Orden rechazada por XMS", CodesOf(request), XmsReason(rejected)),
            _ => OrderMovement.Of("Orden con desenlace en XMS", CodesOf(request), OrderMovement.Token(outcome.Label)),
        };
    }

    /// <summary>Un intento que falló por algo técnico: la etapa y el tipo de fallo, nunca su mensaje. El reintento lo decide el consumo.</summary>
    public static OrderMovement Failed(OrderRequest request, Exception error)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(error);
        return OrderMovement.Of("Orden con fallo técnico en XMS", CodesOf(request), $"etapa {StageOf(error) ?? OrderMovement.None}: {error.GetType().Name}");
    }

    /// <summary>La entrega va a la cola de errores con su acuse <c>failed</c>.</summary>
    public static OrderMovement DeadLettered(DeadLetteredDelivery delivery)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        var dispatch = delivery.Dispatch;
        return OrderMovement.Of(
            "Orden fallida en XMS",
            [dispatch.ServiceOrderCode, delivery.JobCode, dispatch.TargetSystemCode, delivery.OrderId, dispatch.DispatchId.ToString("D")],
            delivery.Permanent ? "a la cola de errores: no se puede procesar" : "a la cola de errores: reintentos agotados");
    }

    /// <summary>El tercero anuló la orden.</summary>
    public static OrderMovement CancellationAccepted(DispatchRecord dispatch, string? ort)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        return OrderMovement.Of($"Orden anulada en {AdapterCatalog.ProviderNameOf(dispatch.Adapter)}", CodesOf(dispatch, ort));
    }

    /// <summary>El tercero no permite anularla: su código y su motivo saneado.</summary>
    public static OrderMovement CancellationRejected(DispatchRecord dispatch, string code, string reason)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        return OrderMovement.Of($"Anulación rechazada por {AdapterCatalog.ProviderNameOf(dispatch.Adapter)}", CodesOf(dispatch, null), ProviderReason(code, [reason]));
    }

    /// <summary>El tercero no respondió o su circuito está abierto: nada se guardó.</summary>
    public static OrderMovement CancellationUnavailable(DispatchRecord dispatch, bool withoutQuota = false)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        return OrderMovement.Of(
            $"Anulación no atendida por {AdapterCatalog.ProviderNameOf(dispatch.Adapter)}", CodesOf(dispatch, null),
            withoutQuota ? "sin cupo de llamadas; no se envió" : "sin respuesta o circuito abierto");
    }

    /// <summary>XMS no anula el envío (desconocido, no aceptado o clave ajena) sin llamar al tercero.</summary>
    public static OrderMovement CancellationConflict(Guid dispatchId, DispatchRecord? dispatch, string reason) =>
        OrderMovement.Of(
            "Anulación no procesada en XMS", dispatch is null ? [dispatchId.ToString("D")] : CodesOf(dispatch, null), MovementText.Redact([reason]));

    private static string?[] CodesOf(OrderRequest request, string? ort = null) =>
        [request.Dispatch?.ServiceOrderCode ?? request.Receipt.ErpCodigo?.Value, JobCodeOf(request.Data), request.Dispatch?.TargetSystemCode, ort,
            request.Receipt.OrderId.Value];

    private static string?[] CodesOf(DispatchRecord dispatch, string? ort) =>
        [dispatch.ErpCodigo?.Value, JobCodeOf(dispatch.Photo), dispatch.TargetSystemCode, ort, dispatch.OrderId.Value];

    // La versión comparable es sentRequest.version × 1 000 000 + dispatch.sequence (D-055): se escribe como la ve SIL.
    private static string VersionOf(OrderVersion version)
    {
        var value = version.Value;
        return value >= ServiceOrderSentContract.DispatchSequenceSpan
            ? string.Create(CultureInfo.InvariantCulture, $"v{value / ServiceOrderSentContract.DispatchSequenceSpan} envío {value % ServiceOrderSentContract.DispatchSequenceSpan}")
            : string.Create(CultureInfo.InvariantCulture, $"versión {value}");
    }

    private static string ProviderReason(string code, IEnumerable<string?> texts) =>
        Cut($"{OrderMovement.Token(code) ?? OrderMovement.None}: {MovementText.Redact(texts)}");

    private static string XmsReason(OrderRejected rejected)
    {
        var origin = rejected.Origin == RejectionOrigin.XmsHomologation ? "homologación" : "validación";
        var errors = rejected.Errors;
        var listed = errors.Take(MaxListedErrors).Select(error =>
            OrderMovement.Token(error.Code) is { } code && error.Field is { Length: > 0 } field ? $"{code}({MovementText.Redact([field])})" : OrderMovement.Token(error.Code) ?? OrderMovement.None);
        var more = errors.Count > MaxListedErrors ? string.Create(CultureInfo.InvariantCulture, $" y {errors.Count - MaxListedErrors} más") : string.Empty;
        return Cut($"{origin}: {string.Join(", ", listed)}{more}");
    }

    private static string? StageOf(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current.Data[AdapterAttributes.Stage] is string stage)
            {
                return OrderMovement.Token(stage);
            }
        }

        return null;
    }

    private static string? JobCodeOf(JsonElement? data) =>
        data is { ValueKind: JsonValueKind.Object } root
        && root.TryGetProperty("job", out var job) && job.ValueKind == JsonValueKind.Object
        && job.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String
            ? code.GetString()
            : null;

    private static string? JobCodeOf(string photo)
    {
        if (string.IsNullOrWhiteSpace(photo))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(photo);
            return JobCodeOf(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Cut(string text) => text.Length <= MovementText.MaxLength ? text : text[..MovementText.MaxLength];
}
