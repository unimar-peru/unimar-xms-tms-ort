using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Domain.Correlation;

namespace Unimar.Xms.Application.Orders;

/// <summary>
/// Fase 1, «reservar» (D-027): en UNA transacción corta abre o actualiza la correlación de la orden y aplica la guardia de versión
/// (RF-XMS-002, RF-XMS-014). La versión queda «en curso» y confirmada antes de llamar al tercero.
/// </summary>
public sealed class OrderIntake(IShortTransaction transaction, OrderReservation reservation)
{
    /// <summary>Reserva la versión. <c>true</c> si hay que procesarla; <c>false</c> si se descartó por vieja.</summary>
    public async Task<bool> ReserveAsync(OrderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var proceed = false;
        var started = Stopwatch.GetTimestamp();
        try
        {
            await transaction.RunAsync(async ct => proceed = await reservation.ApplyAsync(request, ct).ConfigureAwait(false), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            XmsTelemetry.RecordPhase(request.Adapter, "reserve", started);
        }

        return proceed;
    }
}

/// <summary>
/// Cuerpo de la fase 1, que corre dentro de la transacción corta: una versión nueva se abre «en curso»; una versión menor o igual
/// a la ya resuelta se descarta sin efecto; la misma versión en curso sin resultado (orden huérfana: el proceso cayó durante la
/// llamada) se retoma.
/// </summary>
public sealed class OrderReservation(ICorrelationStore store, TimeProvider time, ILogger<OrderReservation> logger)
{
    /// <summary>Aplica la guardia y guarda; <c>false</c> si la versión se descarta por vieja.</summary>
    public async Task<bool> ApplyAsync(OrderRequest request, CancellationToken cancellationToken)
    {
        var receipt = request.Receipt;
        var now = time.GetUtcNow();
        var existing = await store.FindAsync(receipt.Adapter, receipt.OrderId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            store.Add(OrderCorrelation.Open(receipt, now));
        }
        else
        {
            var verdict = existing.Receive(receipt, now);
            if (verdict == VersionVerdict.Stale)
            {
                XmsTelemetry.OrdersDiscarded.Add(1, AdapterAttributes.Tags(receipt.Adapter));
                logger.LogInformation(
                    "Se descarta la versión {Version} de la orden {OrderId}: ya se aplicó la {Applied}.",
                    receipt.Version, receipt.OrderId, existing.LastVersion);
                return false;
            }

            if (verdict == VersionVerdict.Resume)
            {
                logger.LogWarning(
                    "Se retoma la versión {Version} de la orden {OrderId}: quedó en curso sin resultado (¿cayó el proceso?).",
                    receipt.Version, receipt.OrderId);
            }
        }

        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }
}
