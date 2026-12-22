using Microsoft.Extensions.Logging;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Application.Orders;

/// <summary>Una entrega que va a la DLQ: el envío, la traza y si es permanente o se agotaron los reintentos.</summary>
/// <param name="Dispatch">El envío al que responde el acuse.</param>
/// <param name="Trace">Adaptador y localizador de la entrega.</param>
/// <param name="Permanent">Si el mensaje no se puede procesar nunca (sin reintentos) o se agotó el techo.</param>
public sealed record DeadLetteredDelivery(DispatchReference Dispatch, AcknowledgementTrace Trace, bool Permanent)
{
    /// <summary>Código del expediente (<c>job.code</c>), si el mensaje lo trae: solo para la línea de negocio.</summary>
    public string? JobCode { get; init; }

    /// <summary>Id de la orden en SIL (<c>sentOrder.id</c>), si el mensaje lo trae: solo para la línea de negocio.</summary>
    public string? OrderId { get; init; }
}

/// <summary>El reloj, el localizador y el outbox de los acuses que no salen del cierre de una orden.</summary>
public sealed class AcknowledgementOutbox(IResultPublisher publisher, ICorrelationStore unitOfWork, TimeProvider time)
{
    /// <summary>Ahora.</summary>
    public DateTimeOffset Now() => time.GetUtcNow();

    /// <summary>Un localizador nuevo.</summary>
    public TransactionId NewTransaction() => TransactionId.Next(time);

    /// <summary>Deja el acuse en el cambio en curso.</summary>
    public void Stage(TmsOrderAcknowledgement acknowledgement, AcknowledgementTrace trace) => publisher.Stage(acknowledgement, trace);

    /// <summary>Confirma el cambio en curso (dentro de la transacción corta).</summary>
    public Task SaveAsync(CancellationToken cancellationToken) => unitOfWork.SaveChangesAsync(cancellationToken);
}

/// <summary>
/// El acuse <c>failed</c> de ADR-0304 D2.2 (D-057): cuando la política de consumo manda una entrega a la DLQ, XMS deja el acuse en el
/// outbox en su propia transacción corta, ANTES de que el registro salga a la DLQ. No marca el inbox ni toca la correlación: la entrega
/// sigue en la DLQ para reproceso y, si un reproceso la resuelve, su acuse llega tardío y el emisor lo ignora (D4).
/// </summary>
public sealed partial class DeliveryFailures(IShortTransaction transaction, AcknowledgementOutbox outbox, ILogger<DeliveryFailures> logger)
{
    /// <summary>Deja el acuse <c>failed</c> y lo confirma.</summary>
    public async Task RecordAsync(DeadLetteredDelivery delivery, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        var acknowledgement = TmsOrderAcknowledgementFactory.Failed(delivery.Dispatch, delivery.Permanent, outbox.Now());
        await transaction.RunAsync(
            async ct =>
            {
                outbox.Stage(acknowledgement, delivery.Trace);
                await outbox.SaveAsync(ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
        Recorded(logger, delivery.Dispatch.DispatchId, acknowledgement.ReasonCode!);

        // Fuera del consumo ya no hay ámbito de log: la línea de negocio lleva el localizador del acuse (CA-XMS-022).
        using var scope = logger.BeginScope(AdapterAttributes.LogScope(delivery.Trace.Adapter, delivery.Trace.Transaction));
        OrderMovementLog.Write(logger, OrderMovements.DeadLettered(delivery));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Acuse failed del envío {DispatchId} ({ReasonCode}) antes de mandarlo a la DLQ.")]
    private static partial void Recorded(ILogger logger, Guid dispatchId, string reasonCode);
}
