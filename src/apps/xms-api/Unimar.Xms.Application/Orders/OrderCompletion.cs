using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Correlation;

namespace Unimar.Xms.Application.Orders;

/// <summary>
/// Fase 3, «registrar el resultado» (D-027): en UNA transacción corta marca el inbox y registra el desenlace (correlación y
/// outbox); las tres cosas se confirman juntas o ninguna. Si otra entrega del mismo mensaje ya lo resolvió, no hace nada. El desenlace
/// confirmado deja su línea de negocio (CA-XMS-022), una sola vez aunque la llamada se haya repetido.
/// </summary>
public sealed class OrderCompletion(IShortTransaction transaction, OutcomeRecorder recorder, ILogger<OrderCompletion> logger)
{
    /// <summary>Marca el inbox, aplica el desenlace, deja el resultado en el outbox y confirma.</summary>
    public async Task CompleteAsync(OrderRequest request, IOrderOutcome outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(outcome);
        var recorded = false;
        var started = Stopwatch.GetTimestamp();
        try
        {
            await transaction.RunOnceAsync(request, async ct => recorded = await recorder.RecordAsync(request, outcome, ct).ConfigureAwait(false), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            XmsTelemetry.RecordPhase(request.Adapter, "close", started);
        }

        if (recorded)
        {
            var tags = new List<KeyValuePair<string, object?>>(AdapterAttributes.Tags(request.Adapter))
            {
                new("xms.outcome", outcome.Label),
            };
            XmsTelemetry.OrdersProcessed.Add(1, [.. tags]);
            OrderMovementLog.Write(logger, OrderMovements.Completed(request, outcome));
        }
    }

    /// <summary>
    /// Un intento sin desenlace por un fallo técnico: deja la línea con la etapa y el tipo de fallo. No hay nada que confirmar; el consumo
    /// reintenta o manda la entrega a la cola de errores, que deja su propia línea.
    /// </summary>
    public void NoteFailure(OrderRequest request, Exception error) => OrderMovementLog.Write(logger, OrderMovements.Failed(request, error));
}

/// <summary>
/// Cuerpo de la fase 3, que corre dentro de la transacción corta: anota el desenlace en la correlación y deja el acuse de ADR-0304
/// en el outbox, SOLO si la versión sigue «en curso». Si una versión posterior la reemplazó mientras se llamaba al tercero, o ya tiene
/// resultado, no se anota ni se publica nada: el resultado de una versión sale una sola vez aunque la llamada se haya repetido.
/// </summary>
public sealed class OutcomeRecorder(ICorrelationStore store, IResultPublisher publisher, TimeProvider time)
{
    /// <summary>Anota y deja para publicar; <c>false</c> si la versión ya no estaba en curso.</summary>
    public async Task<bool> RecordAsync(OrderRequest request, IOrderOutcome outcome, CancellationToken cancellationToken)
    {
        var receipt = request.Receipt;
        var correlation = await store.FindAsync(receipt.Adapter, receipt.OrderId, cancellationToken).ConfigureAwait(false);
        if (correlation is null || !correlation.AwaitsResultOf(receipt.Version))
        {
            return false;
        }

        var now = time.GetUtcNow();
        Apply(correlation, outcome, now);
        var dispatch = request.Dispatch
            ?? throw new InvalidOperationException("La solicitud no trae el envío de SIL: sin él no hay acuse (ADR-0304 D2).");
        publisher.Stage(TmsOrderAcknowledgementFactory.From(dispatch, outcome, now), new AcknowledgementTrace(receipt.Adapter, receipt.TransactionId));
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static void Apply(OrderCorrelation correlation, IOrderOutcome outcome, DateTimeOffset now)
    {
        switch (outcome)
        {
            case OrderAccepted accepted:
                correlation.Accept(accepted.OrtNumber, now);
                break;
            case OrderRejected rejected:
                correlation.Reject(rejected.Code, now);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Desenlace desconocido.");
        }
    }
}

/// <summary>
/// Caso de uso: procesar una orden de SIL con su adaptador en tres fases (D-027). (1) Reservar: correlación «en curso» y guardia
/// de versión en una transacción corta. (2) Tubería del adaptador: la llamada al tercero, SIN transacción ni conexión de base
/// abierta. (3) Cerrar: resultado, inbox y outbox en otra transacción corta. Si el proceso cae entre (1) y (3), la reentrega
/// retoma la versión en curso y repite la llamada, que es idempotente por <c>erpCodigo</c>.
/// </summary>
public sealed class OrderProcessor(OrderIntake intake, OrderPipeline pipeline, OrderCompletion completion)
{
    /// <summary>Procesa la solicitud; una versión descartada no hace nada más.</summary>
    public async Task ProcessAsync(OrderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var activity = XmsTelemetry.Source.StartActivity("xms.order.process");
        AdapterAttributes.Apply(activity, request.Adapter);
        activity?.SetTag(AdapterAttributes.TransactionId, request.Receipt.TransactionId.Value);
        if (!await intake.ReserveAsync(request, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        IOrderOutcome outcome;
        try
        {
            outcome = await pipeline.RunAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Un apagado no es un fallo de la orden; lo demás deja su línea de fallo y sigue su camino (reintento o cola de errores).
            completion.NoteFailure(request, error);
            throw;
        }

        await completion.CompleteAsync(request, outcome, cancellationToken).ConfigureAwait(false);
    }
}
