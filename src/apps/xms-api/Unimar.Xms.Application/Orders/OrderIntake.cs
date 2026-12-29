using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Domain.Correlation;

namespace Unimar.Xms.Application.Orders;

/// <summary>
/// Fase 1, «reservar» (D-027): en UNA transacción corta abre o actualiza la correlación de la orden y aplica la guardia de versión
/// (RF-XMS-002, RF-XMS-014). La versión queda «en curso» y confirmada antes de llamar al tercero. Confirmada la transacción, deja la
/// línea de negocio: recibida o descartada (CA-XMS-022).
/// </summary>
public sealed class OrderIntake(IShortTransaction transaction, OrderReservation reservation, ILogger<OrderIntake> logger)
{
    /// <summary>Reserva la versión. <c>true</c> si hay que procesarla; <c>false</c> si se descartó por vieja o por orden anulada.</summary>
    public async Task<bool> ReserveAsync(OrderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var verdict = VersionVerdict.Newer;
        var started = Stopwatch.GetTimestamp();
        try
        {
            await transaction.RunAsync(async ct => verdict = await reservation.DecideAsync(request, ct).ConfigureAwait(false), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            XmsTelemetry.RecordPhase(request.Adapter, "reserve", started);
        }

        var proceed = OrderReservation.Proceeds(verdict);
        OrderMovementLog.Write(logger, proceed ? OrderMovements.Received(request, verdict) : OrderMovements.Discarded(request, verdict));
        return proceed;
    }
}

/// <summary>
/// Cuerpo de la fase 1, que corre dentro de la transacción corta: una versión nueva se abre «en curso»; una versión menor o igual
/// a la ya resuelta se descarta sin efecto; la misma versión en curso sin resultado (orden huérfana: el proceso cayó durante la
/// llamada) se retoma.
/// </summary>
public sealed class OrderReservation(ReservationStores stores, TimeProvider time, ILogger<OrderReservation> logger)
{
    /// <summary>Aplica la guardia y guarda; <c>false</c> si la versión se descarta por vieja o porque la orden ya fue anulada.</summary>
    public async Task<bool> ApplyAsync(OrderRequest request, CancellationToken cancellationToken) =>
        Proceeds(await DecideAsync(request, cancellationToken).ConfigureAwait(false));

    /// <summary>Si con el veredicto de la guardia la versión se procesa: nueva o retomada.</summary>
    public static bool Proceeds(VersionVerdict verdict) => verdict is VersionVerdict.Newer or VersionVerdict.Resume;

    /// <summary>Aplica la guardia y guarda; devuelve su veredicto (una orden que no existía es <see cref="VersionVerdict.Newer"/>).</summary>
    public async Task<VersionVerdict> DecideAsync(OrderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var verdict = VersionVerdict.Newer;
        var receipt = request.Receipt;
        var now = time.GetUtcNow();
        var store = stores.Correlations;
        var existing = await store.FindAsync(receipt.Adapter, receipt.OrderId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            store.Add(OrderCorrelation.Open(receipt, now));
        }
        else
        {
            verdict = existing.Receive(receipt, now);
            if (verdict == VersionVerdict.Stale)
            {
                XmsTelemetry.OrdersDiscarded.Add(1, DiscardTags(receipt, "stale"));
                logger.LogInformation(
                    "Se descarta la versión {Version} de la orden {OrderId}: ya se aplicó la {Applied}.",
                    receipt.Version, receipt.OrderId, existing.LastVersion);
                return verdict;
            }

            if (verdict == VersionVerdict.Cancelled)
            {
                // Historia funcional XMS-001 §10.2: «Anulada» es final; SIL no debería mandar cambios de una orden ya anulada.
                XmsTelemetry.OrdersDiscarded.Add(1, DiscardTags(receipt, "cancelled"));
                logger.LogWarning(
                    "Se descarta la versión {Version} de la orden {OrderId} (transacción {TransactionId}): la orden ya fue anulada "
                    + "en el tercero (ORT {OrtNumber}) y no se reenvía.",
                    receipt.Version, receipt.OrderId, receipt.TransactionId, existing.OrtNumber);
                return verdict;
            }

            if (verdict == VersionVerdict.Resume)
            {
                logger.LogWarning(
                    "Se retoma la versión {Version} de la orden {OrderId}: quedó en curso sin resultado (¿cayó el proceso?).",
                    receipt.Version, receipt.OrderId);
            }
        }

        await RememberDispatchAsync(request, now, cancellationToken).ConfigureAwait(false);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return verdict;
    }

    private static KeyValuePair<string, object?>[] DiscardTags(OrderReceipt receipt, string reason) =>
        [.. AdapterAttributes.Tags(receipt.Adapter), new(XmsTelemetry.DiscardReason, reason)];

    // D-058: el envío y su foto quedan registrados la primera vez que se procesan; la anulación síncrona los lee.
    private async Task RememberDispatchAsync(OrderRequest request, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (request.Dispatch is not { } dispatch || request.Data is not { } photo
            || await stores.Dispatches.FindAsync(dispatch.DispatchId, cancellationToken).ConfigureAwait(false) is not null)
        {
            return;
        }

        stores.Dispatches.Add(DispatchRecord.Receive(
            (dispatch.DispatchId, request.Receipt, now), (dispatch.TargetSystemCode, dispatch.TargetSystemMdmReferenceId), photo.GetRawText()));
    }
}

/// <summary>Los almacenes de la fase 1: la correlación y los envíos recibidos.</summary>
/// <param name="Correlations">La correlación por orden (y el guardado de la unidad de trabajo).</param>
/// <param name="Dispatches">Los envíos recibidos (D-058).</param>
public sealed record ReservationStores(ICorrelationStore Correlations, IDispatchStore Dispatches);
