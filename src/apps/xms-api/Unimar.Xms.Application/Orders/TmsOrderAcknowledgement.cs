using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Application.Orders;

/// <summary>
/// Contrato de salida (D-057): el acuse de ADR-0304 D2 en <c>xms.tms-order.event</c>, clave = <c>dispatchId</c>. AsyncAPI propio
/// <c>docs/02-diseno/asyncapi-acuse-tms-xms-001.yaml</c> 1.0.0; los nombres del topic y de los <c>ce_type</c> son <b>propuesta</b> de D3.
/// </summary>
public static class TmsOrderAcknowledgementContract
{
    /// <summary>Topic de evento del acuse.</summary>
    public const string Topic = "xms.tms-order.event";

    /// <summary>El TMS registró la orden.</summary>
    public const string AcceptedType = "xms.tms-order.accepted";

    /// <summary>La orden se rechazó por una regla de negocio.</summary>
    public const string RejectedType = "xms.tms-order.rejected";

    /// <summary>El ACL agotó sus reintentos técnicos.</summary>
    public const string FailedType = "xms.tms-order.failed";

    /// <summary>El TMS anuló la orden (D8.6).</summary>
    public const string CancelledType = "xms.tms-order.cancelled";

    /// <summary>Versión del cuerpo.</summary>
    public const int SchemaVersion = 1;

    /// <summary>Largo máximo del código de causa.</summary>
    public const int ReasonCodeMaxLength = 60;

    /// <summary>Largo máximo del texto saneado.</summary>
    public const int ReasonMaxLength = 500;

    /// <summary>Largo máximo de la referencia externa (n.° de ORT).</summary>
    public const int ExternalReferenceMaxLength = 60;
}

/// <summary>Los resultados del acuse (ADR-0304 D2.2 y D8.6).</summary>
public static class TmsOrderResults
{
    public const string Accepted = "ACCEPTED";

    public const string Rejected = "REJECTED";

    public const string Failed = "FAILED";

    public const string Cancelled = "CANCELLED";
}

/// <summary>El sistema destino del envío, tal como llegó en <c>dispatch.targetSystem</c>.</summary>
/// <param name="Code">Código (<c>LOGAWARE_TMS</c>).</param>
/// <param name="MdmReferenceId">Id en el registro de sistemas de MDM.</param>
public sealed record TmsOrderTarget(string Code, Guid MdmReferenceId);

/// <summary>
/// El cuerpo del acuse (ADR-0304 D2): un registro por <c>ce_type</c>, todos con la misma forma. Se serializa sin omitir nulos, como lo lee
/// SIL (<c>TmsOrderAcknowledgement.cs</c> de <c>sil-api</c>). Sin datos personales: el motivo ya va saneado (ADR-0193).
/// </summary>
public abstract record TmsOrderAcknowledgement
{
    /// <summary>Versión del cuerpo.</summary>
    public int SchemaVersion { get; init; } = TmsOrderAcknowledgementContract.SchemaVersion;

    /// <summary>El <c>ce_id</c> del <c>ServiceOrderSent</c> de la entrega; también la clave del registro.</summary>
    public required Guid DispatchId { get; init; }

    /// <summary><c>ACCEPTED</c>, <c>REJECTED</c>, <c>FAILED</c> o <c>CANCELLED</c>; casa con el <c>ce_type</c>.</summary>
    public abstract string Result { get; }

    /// <summary>El sistema destino.</summary>
    public required TmsOrderTarget TargetSystem { get; init; }

    /// <summary>El «Número ERP» de la orden (el código de la OS); solo traza.</summary>
    public string? ServiceOrderCode { get; init; }

    /// <summary>El número de ORT del TMS.</summary>
    public string? ExternalReference { get; init; }

    /// <summary>Código de causa estable del ACL.</summary>
    public string? ReasonCode { get; init; }

    /// <summary>Texto saneado, en una línea y acotado.</summary>
    public string? Reason { get; init; }

    /// <summary>Instante del resultado en el ACL.</summary>
    public required DateTimeOffset OccurredAt { get; init; }
}

/// <summary>El TMS registró la orden.</summary>
public sealed record TmsOrderAccepted : TmsOrderAcknowledgement
{
    /// <inheritdoc />
    public override string Result => TmsOrderResults.Accepted;
}

/// <summary>La orden se rechazó por una regla de negocio (validación u homologación del ACL, o el TMS).</summary>
public sealed record TmsOrderRejected : TmsOrderAcknowledgement
{
    /// <inheritdoc />
    public override string Result => TmsOrderResults.Rejected;
}

/// <summary>El ACL agotó sus reintentos técnicos; la entrega va a la DLQ.</summary>
public sealed record TmsOrderFailed : TmsOrderAcknowledgement
{
    /// <inheritdoc />
    public override string Result => TmsOrderResults.Failed;
}

/// <summary>El TMS anuló la orden (ADR-0304 D8.6).</summary>
public sealed record TmsOrderCancelled : TmsOrderAcknowledgement
{
    /// <inheritdoc />
    public override string Result => TmsOrderResults.Cancelled;
}

/// <summary>Arma los acuses a partir del envío y del desenlace.</summary>
public static class TmsOrderAcknowledgementFactory
{
    /// <summary>Código de causa del acuse <c>failed</c> por reintentos agotados.</summary>
    public const string ExhaustedCode = "xms.delivery.exhausted";

    /// <summary>Código de causa del acuse <c>failed</c> de una entrega que el ACL no puede procesar.</summary>
    public const string PermanentCode = "xms.delivery.permanent";

    private const string ExhaustedReason = "El ACL agotó sus reintentos hacia el TMS; la entrega queda en la cola de errores para revisión.";

    private const string PermanentReason = "El ACL no pudo procesar la entrega; queda en la cola de errores para revisión.";

    /// <summary>El acuse que corresponde al desenlace de la llamada al TMS.</summary>
    public static TmsOrderAcknowledgement From(DispatchReference dispatch, IOrderOutcome outcome, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        ArgumentNullException.ThrowIfNull(outcome);
        return outcome switch
        {
            OrderAccepted accepted => new TmsOrderAccepted
            {
                DispatchId = dispatch.DispatchId, TargetSystem = Target(dispatch), ServiceOrderCode = dispatch.ServiceOrderCode,
                ExternalReference = Cut(accepted.OrtNumber, TmsOrderAcknowledgementContract.ExternalReferenceMaxLength), OccurredAt = now,
            },
            OrderRejected rejected => new TmsOrderRejected
            {
                DispatchId = dispatch.DispatchId, TargetSystem = Target(dispatch), ServiceOrderCode = dispatch.ServiceOrderCode,
                ReasonCode = Cut(rejected.Code, TmsOrderAcknowledgementContract.ReasonCodeMaxLength), Reason = Sanitized(ReasonOf(rejected)), OccurredAt = now,
            },
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Desenlace desconocido."),
        };
    }

    /// <summary>El acuse <c>failed</c> que se publica antes de mandar la entrega a la DLQ.</summary>
    public static TmsOrderFailed Failed(DispatchReference dispatch, bool permanent, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        return new TmsOrderFailed
        {
            DispatchId = dispatch.DispatchId, TargetSystem = Target(dispatch), ServiceOrderCode = dispatch.ServiceOrderCode,
            ReasonCode = permanent ? PermanentCode : ExhaustedCode, Reason = permanent ? PermanentReason : ExhaustedReason, OccurredAt = now,
        };
    }

    /// <summary>El acuse <c>cancelled</c> de una anulación aceptada por el TMS (D8.6).</summary>
    public static TmsOrderCancelled Cancelled(DispatchReference dispatch, string? externalReference, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        return new TmsOrderCancelled
        {
            DispatchId = dispatch.DispatchId, TargetSystem = Target(dispatch), ServiceOrderCode = dispatch.ServiceOrderCode,
            ExternalReference = Cut(externalReference, TmsOrderAcknowledgementContract.ExternalReferenceMaxLength), OccurredAt = now,
        };
    }

    /// <summary>El motivo en una línea, sin saltos y acotado a 500 caracteres (D2.5).</summary>
    public static string? Sanitized(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return null;
        }

        var line = string.Join(' ', reason.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return Cut(line, TmsOrderAcknowledgementContract.ReasonMaxLength);
    }

    // Todos los motivos de la orden, no solo el primero: «código: mensaje (campo)», separados por «; ».
    private static string ReasonOf(OrderRejected rejected) =>
        rejected.Errors.Count <= 1
            ? rejected.Reason
            : string.Join("; ", rejected.Errors.Select(Describe));

    private static string Describe(Error error) => error.Field is null ? $"{error.Code}: {error.Message}" : $"{error.Code}: {error.Message} ({error.Field})";

    private static TmsOrderTarget Target(DispatchReference dispatch) => new(dispatch.TargetSystemCode, dispatch.TargetSystemMdmReferenceId);

    private static string? Cut(string? text, int max) => text is null || text.Length <= max ? text : text[..max];
}
