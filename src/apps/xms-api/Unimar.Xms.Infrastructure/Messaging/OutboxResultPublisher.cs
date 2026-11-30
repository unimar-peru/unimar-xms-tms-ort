using Unimar.Shells.Net.Messaging.Outbox.EfCore.SqlServer;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;

namespace Unimar.Xms.Infrastructure.Messaging;

/// <summary>
/// Deja el resultado en el outbox (<c>[xms_messaging].[OutboxMessages]</c>) como una fila más del cambio en curso del
/// contexto: NO guarda; la confirma el <c>SaveChanges</c> de la orden, así que se confirman juntos el efecto, la marca del
/// inbox y el resultado, o ninguno (ADR-0033). Nunca publica: eso es del relay. Añade a las cabeceras el baggage con el
/// localizador y los atributos del adaptador.
/// </summary>
internal sealed class OutboxResultPublisher(OutboxWriter writer) : IResultPublisher
{
    /// <summary>Actor con que se anotan los mensajes de XMS.</summary>
    internal const string Actor = "xms";

    public void Stage(OrderDeliveryEvent result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var row = writer.Stage(result, Actor);
        row.Headers = TransactionHeaders.Write(row.Headers, result);
    }
}
