using Unimar.Shells.Net.Messaging;
using Unimar.Xms.Application.Messaging;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Application.Orders;

/// <summary>
/// Manejador común de los eventos de orden de SIL: arma la solicitud con el adaptador del grupo y el localizador adoptado
/// (o uno nuevo si no llegó ninguno válido) y la entrega al caso de uso. Un mensaje inválido es permanente: va a la DLQ sin
/// reintentos.
/// </summary>
/// <typeparam name="TMessage">Evento de SIL que maneja.</typeparam>
public abstract class SilOrderHandler<TMessage>(OrderProcessor processor, IConsumptionScope scope, TimeProvider time)
    : IIntegrationEventHandler<TMessage>
    where TMessage : SilOrderEvent
{
    /// <summary>Qué pide este tipo de mensaje.</summary>
    protected abstract OrderAction Action { get; }

    /// <inheritdoc />
    public Task HandleAsync(TMessage message, IntegrationMessageContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(context);
        var transaction = scope.Transaction ?? TransactionId.Next(time);
        var request = OrderRequestFactory.Create(message, Action, new OrderReceiptContext(scope.Adapter, transaction, context.MessageId));
        return request.IsSuccess
            ? processor.ProcessAsync(request.Value, cancellationToken)
            : throw new Resilience.PermanentOrderException($"{request.Error.Code}: {request.Error.Message}");
    }
}

/// <summary>Maneja <see cref="SilOrderIssued"/>: alta o reenvío.</summary>
public sealed class SilOrderIssuedHandler(OrderProcessor processor, IConsumptionScope scope, TimeProvider time)
    : SilOrderHandler<SilOrderIssued>(processor, scope, time)
{
    /// <inheritdoc />
    protected override OrderAction Action => OrderAction.Upsert;
}

/// <summary>Maneja <see cref="SilOrderCancelled"/>: anulación.</summary>
public sealed class SilOrderCancelledHandler(OrderProcessor processor, IConsumptionScope scope, TimeProvider time)
    : SilOrderHandler<SilOrderCancelled>(processor, scope, time)
{
    /// <inheritdoc />
    protected override OrderAction Action => OrderAction.Cancel;
}
