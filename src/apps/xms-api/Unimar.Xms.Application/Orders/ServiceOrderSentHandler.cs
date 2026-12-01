using Microsoft.Extensions.Logging;
using Unimar.Shells.Net.Messaging;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Messaging;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Application.Orders;

/// <summary>
/// Manejador de <see cref="ServiceOrderSent"/> (D-055): si el envío va al sistema destino del adaptador del grupo, arma la solicitud con
/// ese adaptador y el localizador adoptado (o uno nuevo si no llegó ninguno válido) y la entrega al caso de uso. Un envío a otro sistema,
/// o sin envío, se ignora: el offset se confirma sin efecto. Un mensaje inválido es permanente: va a la DLQ sin reintentos.
/// </summary>
public sealed class ServiceOrderSentHandler(OrderProcessor processor, IConsumptionScope scope, DispatchRouting routing)
    : IIntegrationEventHandler<ServiceOrderSent>
{
    /// <inheritdoc />
    public Task HandleAsync(ServiceOrderSent message, IntegrationMessageContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(context);
        var adapter = scope.Adapter;
        if (!routing.IsFor(adapter, message, context.MessageId))
        {
            return Task.CompletedTask;
        }

        var request = OrderRequestFactory.Create(message, new OrderReceiptContext(adapter, routing.TransactionOf(scope), context.MessageId));
        return request.IsSuccess
            ? processor.ProcessAsync(request.Value, cancellationToken)
            : throw new Resilience.PermanentOrderException($"{request.Error.Code}: {request.Error.Message}");
    }
}

/// <summary>Qué envíos atiende cada adaptador (su sistema destino) y con qué localizador entran.</summary>
public sealed partial class DispatchRouting(TimeProvider time, ILogger<DispatchRouting> logger)
{
    /// <summary>Si el envío va al sistema destino de <paramref name="adapter"/>; si no, lo deja trazado y devuelve <c>false</c>.</summary>
    public bool IsFor(AdapterCode adapter, ServiceOrderSent message, Guid dispatchId)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        ArgumentNullException.ThrowIfNull(message);
        var expected = AdapterCatalog.TargetSystemOf(adapter);
        var target = message.Dispatch?.TargetSystem?.Code;
        if (expected is not null && string.Equals(target, expected, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        NotForThisAdapter(logger, dispatchId, target ?? "(sin dispatch)", adapter.ToString());
        return false;
    }

    /// <summary>El localizador adoptado de la entrada o, si no llegó uno válido, uno nuevo.</summary>
    public TransactionId TransactionOf(IConsumptionScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return scope.Transaction ?? TransactionId.Next(time);
    }

    // Una propiedad estructurada por argumento: la plantilla impone la firma.
#pragma warning disable S107
    [LoggerMessage(Level = LogLevel.Information, Message = "Se ignora el envío {DispatchId}: va a {TargetSystem}, no al sistema del adaptador {Adapter}.")]
    private static partial void NotForThisAdapter(ILogger logger, Guid dispatchId, string targetSystem, string adapter);
#pragma warning restore S107
}
