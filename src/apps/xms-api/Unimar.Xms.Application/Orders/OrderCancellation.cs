using System.Text.Json;
using Microsoft.Extensions.Logging;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Application.Orders;

/// <summary>Lo que pide SIL al anular (D-058, ADR-0304 D8): la clave de idempotencia y el envío aceptado.</summary>
/// <param name="IdempotencyKey">La clave de la petición (el <c>ce_id</c> del envío).</param>
/// <param name="DispatchId">El envío a anular.</param>
public sealed record CancellationCommand(string IdempotencyKey, Guid DispatchId)
{
    /// <summary>El cliente de servicio que la pide (<c>azp</c> del token, unimar_arch#ADR-0308 D5.5).</summary>
    public required string Caller { get; init; }

    /// <summary>
    /// Correo registrado de quien anula, tal como llegó; <c>null</c> si la petición no lo trae. Es un dato personal: pasa al adaptador y no
    /// se guarda ni se registra.
    /// </summary>
    public string? SenderEmail { get; init; }
}

/// <summary>El desenlace de una anulación síncrona.</summary>
public abstract record CancellationResult
{
    private CancellationResult()
    {
    }

    /// <summary>El tercero anuló (o ya estaba anulada): <c>200</c>.</summary>
    public sealed record Accepted(string? ExternalReference) : CancellationResult;

    /// <summary>El tercero no permite anularla, o XMS no puede pedírselo (falta un dato): <c>422</c> con el motivo saneado.</summary>
    public sealed record Rejected(string ReasonCode, string Reason) : CancellationResult;

    /// <summary>El envío no es una entrega aceptada que XMS conozca (D8.7): <c>409</c>, sin llamar al tercero.</summary>
    public sealed record Conflict(string Reason) : CancellationResult;

    /// <summary>El tercero no respondió o su circuito está abierto: <c>503</c> con <c>Retry-After</c>; nada se guarda.</summary>
    public sealed record Unavailable(AdapterCode Adapter) : CancellationResult
    {
        /// <summary>Si no salió por falta de cupo de llamadas al tercero, cuánto falta para que lo haya; si no, <c>null</c>.</summary>
        public TimeSpan? QuotaIn { get; init; }
    }
}

/// <summary>Los almacenes que usa la anulación.</summary>
/// <param name="Dispatches">Los envíos recibidos.</param>
/// <param name="Cancellations">Los resultados guardados por clave.</param>
/// <param name="Correlations">La correlación de las órdenes.</param>
public sealed record CancellationStores(IDispatchStore Dispatches, ICancellationStore Cancellations, ICorrelationStore Correlations);

/// <summary>
/// Caso de uso: anular en el tercero la orden de un envío aceptado, de forma síncrona e idempotente (ADR-0304 D8, D-058). (1) Si la clave ya
/// tiene resultado, lo devuelve sin llamar a nadie. (2) Exige que el envío sea el aceptado de su orden. (3) Llama a la tubería del
/// adaptador con la acción «anular», la foto del envío y el correo de quien anula, SIN transacción abierta. (4) Guarda la respuesta del
/// tercero por clave y, si aceptó, pasa la correlación a «anulada» y deja el acuse <c>xms.tms-order.cancelled</c> en el outbox, en una
/// transacción corta. Cada desenlace deja su línea de negocio (CA-XMS-022) después de guardarse; una respuesta repetida por la clave no la
/// repite.
/// </summary>
public sealed class OrderCancellation(OrderPipeline pipeline, CancellationRecording recording, ILogger<OrderCancellation> logger)
{
    /// <summary>Atiende la anulación.</summary>
    public async Task<CancellationResult> CancelAsync(CancellationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var stores = recording.Stores;
        var stored = await stores.Cancellations.FindAsync(command.IdempotencyKey, cancellationToken).ConfigureAwait(false);
        if (stored is not null)
        {
            return stored.BelongsTo(command.Caller)
                ? Replay(stored)
                : Conflict(command, null, "La clave de idempotencia ya la usó otro cliente: no se repite ni se anula nada (ADR-0308 D5.5).");
        }

        var dispatch = await stores.Dispatches.FindAsync(command.DispatchId, cancellationToken).ConfigureAwait(false);
        if (dispatch is null)
        {
            return Conflict(command, null, "XMS no conoce el envío: no lo recibió o no es de un adaptador encendido.");
        }

        var correlation = await stores.Correlations.FindAsync(dispatch.Adapter, dispatch.OrderId, cancellationToken).ConfigureAwait(false);
        if (!dispatch.IsAcceptedIn(correlation))
        {
            return Conflict(command, dispatch, "El envío no es el aceptado por el TMS: solo se anula una entrega con acuse ACCEPTED.");
        }

        IOrderOutcome outcome;
        try
        {
            outcome = await pipeline.RunAsync(recording.RequestFor(dispatch, command.SenderEmail), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is ProviderUnavailableException or CircuitOpenException)
        {
            var quota = CallQuotaExhaustedException.In(error);
            OrderMovementLog.Write(logger, OrderMovements.CancellationUnavailable(dispatch, quota is not null));
            return new CancellationResult.Unavailable(dispatch.Adapter) { QuotaIn = quota?.RetryIn };
        }

        var result = await recording.RecordAsync(new CancellationAttempt(command, dispatch, outcome, correlation!.OrtNumber), cancellationToken).ConfigureAwait(false);
        switch (result)
        {
            case CancellationResult.Accepted accepted:
                OrderMovementLog.Write(logger, OrderMovements.CancellationAccepted(dispatch, accepted.ExternalReference));
                break;
            case CancellationResult.Rejected rejected:
                OrderMovementLog.Write(logger, OrderMovements.CancellationRejected(dispatch, rejected.ReasonCode, rejected.Reason));
                break;
        }

        return result;
    }

    private CancellationResult.Conflict Conflict(CancellationCommand command, DispatchRecord? dispatch, string reason)
    {
        OrderMovementLog.Write(logger, OrderMovements.CancellationConflict(command.DispatchId, dispatch, reason));
        return new CancellationResult.Conflict(reason);
    }

    private static CancellationResult Replay(CancellationRecord stored) => stored.Accepted
        ? new CancellationResult.Accepted(stored.ExternalReference)
        : new CancellationResult.Rejected(stored.ReasonCode ?? string.Empty, stored.Reason ?? string.Empty);
}

/// <summary>Una anulación ya resuelta, por el tercero o por un rechazo previo de XMS.</summary>
/// <param name="Command">La petición.</param>
/// <param name="Dispatch">El envío anulado.</param>
/// <param name="Outcome">El desenlace de la tubería.</param>
/// <param name="KnownOrt">La ORT que XMS ya conocía, por si el tercero no la repite.</param>
public sealed record CancellationAttempt(CancellationCommand Command, DispatchRecord Dispatch, IOrderOutcome Outcome, string? KnownOrt);

/// <summary>
/// La parte transaccional de la anulación: arma la solicitud de la tubería desde el envío guardado y registra el resultado por clave con
/// su acuse, en una transacción corta.
/// </summary>
public sealed class CancellationRecording(IShortTransaction transaction, CancellationStores stores, AcknowledgementOutbox outbox)
{
    /// <summary>Los almacenes de la anulación, también para las lecturas previas del caso de uso.</summary>
    public CancellationStores Stores => stores;

    /// <summary>
    /// La solicitud «anular» con la foto del envío, de la que el adaptador saca lo que su mensaje de anulación necesita, y el correo de quien
    /// anula, que la foto no lleva.
    /// </summary>
    public OrderRequest RequestFor(DispatchRecord dispatch, string? senderEmail)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        var receipt = new OrderReceipt(dispatch.Adapter, dispatch.OrderId, dispatch.Version, outbox.NewTransaction(), dispatch.ErpCodigo);
        using var photo = JsonDocument.Parse(dispatch.Photo);
        return new OrderRequest(receipt, OrderAction.Cancel, photo.RootElement.Clone())
        {
            MessageId = dispatch.DispatchId,
            Dispatch = ReferenceOf(dispatch),
            SenderEmail = senderEmail,
        };
    }

    /// <summary>
    /// Guarda la respuesta del tercero por clave y, si aceptó, pasa la correlación a «anulada» y deja el acuse <c>cancelled</c>, todo en la
    /// misma transacción; devuelve el resultado. Un rechazo propio de XMS no se guarda: el tercero no llegó a opinar y su causa se corrige (el
    /// correo de quien anula, una equivalencia). Como la clave es el envío, guardarlo impediría anular esa orden para siempre.
    /// </summary>
    public async Task<CancellationResult> RecordAsync(CancellationAttempt attempt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        var dispatch = attempt.Dispatch;
        var of = (attempt.Command.IdempotencyKey, dispatch.DispatchId, attempt.Command.Caller);
        var now = outbox.Now();
        var (record, answer) = attempt.Outcome switch
        {
            OrderAccepted accepted => Accepted(of, accepted.OrtNumber ?? attempt.KnownOrt, now),
            OrderRejected rejected => Rejected(of, rejected, now),
            _ => throw new ArgumentOutOfRangeException(nameof(attempt), attempt.Outcome, "Desenlace desconocido."),
        };
        if (attempt.Outcome is OrderRejected { Origin: not RejectionOrigin.Provider })
        {
            return answer;
        }

        await transaction.RunAsync(
            async ct =>
            {
                stores.Cancellations.Add(record);
                if (record.Accepted)
                {
                    var correlation = await stores.Correlations.FindAsync(dispatch.Adapter, dispatch.OrderId, ct).ConfigureAwait(false);
                    correlation?.Cancel(dispatch.Version, now);
                    var acknowledgement = TmsOrderAcknowledgementFactory.Cancelled(ReferenceOf(dispatch), record.ExternalReference, now);
                    outbox.Stage(acknowledgement, new AcknowledgementTrace(dispatch.Adapter, outbox.NewTransaction()));
                }

                await outbox.SaveAsync(ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
        return answer;
    }

    private static (CancellationRecord, CancellationResult) Accepted((string IdempotencyKey, Guid DispatchId, string Caller) of, string? ort, DateTimeOffset now) =>
        (CancellationRecord.AcceptedBy(of, ort, now), new CancellationResult.Accepted(ort));

    private static (CancellationRecord, CancellationResult) Rejected((string IdempotencyKey, Guid DispatchId, string Caller) of, OrderRejected rejected, DateTimeOffset now)
    {
        var reason = TmsOrderAcknowledgementFactory.Sanitized(rejected.Reason) ?? rejected.Code;
        return (CancellationRecord.RejectedBy(of, (rejected.Code, reason), now), new CancellationResult.Rejected(rejected.Code, reason));
    }

    private static DispatchReference ReferenceOf(DispatchRecord dispatch) =>
        new(dispatch.DispatchId, dispatch.TargetSystemCode, dispatch.TargetSystemMdmReferenceId, dispatch.ErpCodigo?.Value);
}
