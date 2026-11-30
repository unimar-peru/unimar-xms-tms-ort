using Unimar.Shells.Net.Messaging;
using Unimar.Shells.Net.Messaging.Outbox.EfCore.SqlServer;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure.Messaging;

/// <summary>
/// Transacción corta sobre el contexto de XMS (D-027). Usa <see cref="IMessagingTransaction{TDbContext}"/> del bloque de mensajería
/// (estrategia de ejecución, begin, commit, descarte de lo leído al repetir) y el <c>InboxMarker</c> del bloque para marcar el
/// mensaje en la misma transacción. Al terminar limpia el rastreador: la fase siguiente relee la fila de la base y no arrastra el
/// estado de la anterior. Recuerda si la entrega fue un duplicado para informarlo a <see cref="XmsInboxStore"/>.
/// </summary>
internal sealed class EfShortTransaction(IMessagingTransaction<XmsDbContext> inner, XmsDbContext db, TimeProvider time) : IShortTransaction
{
    /// <summary>Si alguna marca de esta entrega resultó ser de un mensaje ya resuelto.</summary>
    public bool Duplicate { get; private set; }

    public async Task RunAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        try
        {
            await inner.ExecuteAsync(Counted(work), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    // La métrica cuenta la transacción cuando de verdad está abierta (con conexión tomada del pool), no mientras espera una.
    private static Func<CancellationToken, Task> Counted(Func<CancellationToken, Task> work) => async ct =>
    {
        XmsTelemetry.OpenTransactions.Add(1);
        try
        {
            await work(ct).ConfigureAwait(false);
        }
        finally
        {
            XmsTelemetry.OpenTransactions.Add(-1);
        }
    };

    public async Task<bool> RunOnceAsync(OrderRequest request, Func<CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(work);
        var group = AdapterNaming.ConsumerGroup(request.Adapter);
        var executed = false;
        await RunAsync(async ct =>
        {
            executed = await InboxMarker.TryMarkAsync(db, group, request.MessageId, time.GetUtcNow().UtcDateTime, ct).ConfigureAwait(false);
            if (executed)
            {
                await work(ct).ConfigureAwait(false);
            }
        }, cancellationToken).ConfigureAwait(false);
        Duplicate |= !executed;
        return executed;
    }
}

/// <summary>
/// <see cref="IInboxStore"/> de XMS en lugar del <c>EfCoreInboxStore</c> del bloque, que ejecuta el manejador DENTRO de su
/// transacción (hasta 30 s con la llamada a LOGAWARE, una conexión retenida por orden). Este no abre transacción: el caso de uso
/// reserva y cierra con transacciones cortas y marca el inbox en la de cierre (<see cref="EfShortTransaction"/>), de modo que la marca
/// y el efecto siguen confirmándose juntos (ADR-0254 D4.2). Es el puerto que el bloque deja sustituir; el paquete no se toca.
/// </summary>
internal sealed class XmsInboxStore(EfShortTransaction transaction) : IInboxStore
{
    public async Task<bool> TryExecuteOnceAsync(string consumer, Guid messageId, Func<CancellationToken, Task> effect, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(effect);
        await effect(cancellationToken).ConfigureAwait(false);
        return !transaction.Duplicate;
    }
}
