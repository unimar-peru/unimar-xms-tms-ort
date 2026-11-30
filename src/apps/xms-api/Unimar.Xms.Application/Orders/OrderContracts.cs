using System.Text.Json;
using Unimar.Shells.Net.Messaging;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Application.Orders;

/// <summary>
/// Contrato de entrada: lo que XMS consume de SIL. El topic y los <c>ce_type</c> son <b>propuesta a SIL</b> (D-009, SP-XMS-01);
/// SIL los fija como emisor. XMS filtra por <c>ce_type</c> exacto e ignora y confirma el resto (ADR-0249 D6).
/// </summary>
public static class SilOrderSubscriptions
{
    /// <summary>Topic de eventos de solicitud de SIL (propuesta).</summary>
    public const string Topic = "sil.solicitud.evento";

    /// <summary><c>ce_type</c> de una orden de transporte emitida o modificada (propuesta).</summary>
    public const string IssuedType = "sil.solicitud.orden-transporte-emitida";

    /// <summary><c>ce_type</c> de una orden de transporte anulada (propuesta).</summary>
    public const string CancelledType = "sil.solicitud.orden-transporte-anulada";
}

/// <summary>Cuerpo común de los eventos de orden de SIL (lector tolerante: solo lo que XMS usa).</summary>
/// <param name="OrderId">Id de la orden: es también la clave del mensaje.</param>
/// <param name="Version">Versión comparable de la orden.</param>
public abstract record SilOrderEvent(string OrderId, long Version) : IIntegrationEvent
{
    /// <summary>Código en el ERP del tercero, si SIL lo conoce.</summary>
    public string? ErpCodigo { get; init; }

    /// <summary>Datos de la orden que el adaptador traduce; XMS no los interpreta.</summary>
    public JsonElement? Data { get; init; }
}

/// <summary>Orden de transporte emitida o modificada.</summary>
/// <param name="OrderId">Id de la orden.</param>
/// <param name="Version">Versión de la orden.</param>
public sealed record SilOrderIssued(string OrderId, long Version) : SilOrderEvent(OrderId, Version);

/// <summary>Orden de transporte anulada.</summary>
/// <param name="OrderId">Id de la orden.</param>
/// <param name="Version">Versión de la orden.</param>
public sealed record SilOrderCancelled(string OrderId, long Version) : SilOrderEvent(OrderId, Version);

/// <summary>Qué pide el mensaje: crear o cambiar la orden, o anularla.</summary>
public enum OrderAction
{
    /// <summary>Alta o reenvío completo.</summary>
    Upsert = 0,

    /// <summary>Anulación.</summary>
    Cancel = 1,
}

/// <summary>La orden ya validada que entra a la tubería de un adaptador.</summary>
/// <param name="Receipt">Lo recibido: adaptador, orden, versión, localizador y código ERP.</param>
/// <param name="Action">Qué se pide.</param>
/// <param name="Data">Datos de la orden tal como los emitió SIL.</param>
public sealed record OrderRequest(OrderReceipt Receipt, OrderAction Action, JsonElement? Data)
{
    /// <summary>Identificador del mensaje de SIL (<c>ce_id</c>): la clave del inbox.</summary>
    public required Guid MessageId { get; init; }

    /// <summary>Adaptador que procesa la orden.</summary>
    public AdapterCode Adapter => Receipt.Adapter;
}

/// <summary>Resultado de procesar una orden en el adaptador.</summary>
public interface IOrderOutcome
{
    /// <summary>Nombre estable del desenlace para métricas y registros: <c>accepted</c> o <c>rejected</c>.</summary>
    string Label { get; }
}

/// <summary>El tercero aceptó la orden y devolvió su número.</summary>
/// <param name="OrtNumber">Número de la orden en el tercero (n.° de ORT); <c>null</c> si el tercero aceptó sin devolverlo (B-15).</param>
public sealed record OrderAccepted(string? OrtNumber) : IOrderOutcome
{
    /// <inheritdoc />
    public string Label => "accepted";
}

/// <summary>La orden se rechazó por validación o por decisión del tercero; no se reintenta (D-008).</summary>
/// <param name="Code">Código estable del motivo (el del primer error).</param>
/// <param name="Reason">Motivo legible, sin datos personales (S-34).</param>
/// <param name="Origin">Quién rechazó: validación o homologación de XMS, o el tercero.</param>
public sealed record OrderRejected(string Code, string Reason, RejectionOrigin Origin) : IOrderOutcome
{
    /// <summary>Todos los errores del rechazo; si no se informan, el único es el código y el motivo.</summary>
    public IReadOnlyList<Error> Errors
    {
        get => field is { Count: > 0 } ? field : [new Error(Code, Reason)];
        init;
    }

    /// <summary>Rechazo con todos los hallazgos de <paramref name="error"/> (un error simple o el resumen de varios).</summary>
    public static OrderRejected From(Error error, RejectionOrigin origin) =>
        new(error.Code, error.Message, origin) { Errors = error.Flatten() };

    /// <inheritdoc />
    public string Label => "rejected";
}

/// <summary>Fallos de traducción de un mensaje de SIL al dominio de XMS.</summary>
public static class OrderRequestFactory
{
    /// <summary>Convierte el mensaje en una solicitud; un mensaje inválido devuelve el primer error.</summary>
    public static Result<OrderRequest> Create(SilOrderEvent message, OrderAction action, OrderReceiptContext context)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(context);
        var orderId = Domain.Orders.OrderId.Create(message.OrderId);
        if (orderId.IsFailure)
        {
            return Result<OrderRequest>.Failure(orderId.Error);
        }

        var version = Domain.Orders.OrderVersion.Create(message.Version);
        if (version.IsFailure)
        {
            return Result<OrderRequest>.Failure(version.Error);
        }

        Domain.Orders.ErpCodigo? erp = null;
        if (message.ErpCodigo is not null)
        {
            var parsed = Domain.Orders.ErpCodigo.Create(message.ErpCodigo);
            if (parsed.IsFailure)
            {
                return Result<OrderRequest>.Failure(parsed.Error);
            }

            erp = parsed.Value;
        }

        var receipt = new OrderReceipt(context.Adapter, orderId.Value, version.Value, context.Transaction, erp);
        return Result<OrderRequest>.Success(new OrderRequest(receipt, action, message.Data) { MessageId = context.MessageId });
    }
}

/// <summary>Lo que el consumo aporta a la solicitud: el adaptador y el localizador adoptado.</summary>
/// <param name="Adapter">Adaptador del grupo de consumo.</param>
/// <param name="Transaction">Localizador adoptado de la entrada.</param>
/// <param name="MessageId">Identificador del mensaje (<c>ce_id</c>).</param>
public sealed record OrderReceiptContext(AdapterCode Adapter, TransactionId Transaction, Guid MessageId);
