using System.Text.Json;
using Unimar.Shells.Net.Messaging;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Application.Orders;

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

    /// <summary>
    /// El envío de SIL que origina la solicitud (ADR-0304 D2): con él se arma el acuse. Nulo solo en las solicitudes que no salen de un
    /// <c>ServiceOrderSent</c> (pruebas del núcleo).
    /// </summary>
    public DispatchReference? Dispatch { get; init; }

    /// <summary>
    /// Correo registrado del usuario que transfirió la orden en el sistema de origen, tal como llegó; <c>null</c> si el evento no lo trae y
    /// siempre en una anulación. Es un dato personal: solo vive en memoria, fuera de <see cref="Data"/>, para que no se guarde con el envío.
    /// </summary>
    public string? SenderEmail { get; init; }

    /// <summary>Adaptador que procesa la orden.</summary>
    public AdapterCode Adapter => Receipt.Adapter;
}

/// <summary>El envío al que responde el acuse (ADR-0304 D2): su <c>ce_id</c>, el sistema destino y el «Número ERP» de la orden.</summary>
/// <param name="DispatchId">El <c>ce_id</c> del <c>ServiceOrderSent</c>: el id del envío en SIL y la clave del acuse.</param>
/// <param name="TargetSystemCode">Código del sistema destino (<c>LOGAWARE_TMS</c>).</param>
/// <param name="TargetSystemMdmReferenceId">Id del sistema destino en el registro de sistemas de MDM.</param>
/// <param name="ServiceOrderCode">Código de la orden de servicio (el «Número ERP»); solo traza.</param>
public sealed record DispatchReference(Guid DispatchId, string TargetSystemCode, Guid TargetSystemMdmReferenceId, string? ServiceOrderCode);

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

/// <summary>Traducción de un <see cref="ServiceOrderSent"/> de SIL a una solicitud del dominio de XMS (D-055).</summary>
public static class OrderRequestFactory
{
    /// <summary>Error de un mensaje sin la orden enviada, su solicitud o su envío.</summary>
    public static readonly Error Incomplete = new(
        "service-order-sent.incomplete", "El ServiceOrderSent no trae sentOrder.id, sentRequest.version o dispatch con su sistema destino.");

    /// <summary>Error de una versión del cuerpo que XMS no lee.</summary>
    public static readonly Error UnsupportedSchema = new(
        "service-order-sent.schema", $"XMS solo lee la versión {ServiceOrderSentContract.SupportedSchemaVersion} del cuerpo de ServiceOrderSent.");

    /// <summary>Error de un número de envío fuera de rango.</summary>
    public static readonly Error DispatchSequenceOutOfRange = new(
        "service-order-sent.dispatch.sequence", $"dispatch.sequence debe estar entre 1 y {ServiceOrderSentContract.DispatchSequenceSpan - 1}.");

    /// <summary>
    /// Convierte el mensaje en una solicitud de alta o reenvío; un mensaje inválido devuelve el primer error. La versión comparable es
    /// <c>sentRequest.version × 1 000 000 + dispatch.sequence</c> (D-055) y el «Número ERP», <c>sentOrder.code</c>.
    /// </summary>
    public static Result<OrderRequest> Create(ServiceOrderSent message, OrderReceiptContext context)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(context);
        if (message.SchemaVersion != ServiceOrderSentContract.SupportedSchemaVersion)
        {
            return Result<OrderRequest>.Failure(UnsupportedSchema);
        }

        var parts = Parts.Of(message);
        if (parts is null)
        {
            return Result<OrderRequest>.Failure(Incomplete);
        }

        if ((long)parts.Sequence is < 1 or >= ServiceOrderSentContract.DispatchSequenceSpan)
        {
            return Result<OrderRequest>.Failure(DispatchSequenceOutOfRange);
        }

        var orderId = Domain.Orders.OrderId.Create(parts.OrderId);
        if (orderId.IsFailure)
        {
            return Result<OrderRequest>.Failure(orderId.Error);
        }

        var version = Domain.Orders.OrderVersion.Create(checked((parts.RequestVersion * ServiceOrderSentContract.DispatchSequenceSpan) + parts.Sequence));
        if (version.IsFailure)
        {
            return Result<OrderRequest>.Failure(version.Error);
        }

        Domain.Orders.ErpCodigo? erp = null;
        if (parts.OrderCode is not null)
        {
            var parsed = Domain.Orders.ErpCodigo.Create(parts.OrderCode);
            if (parsed.IsFailure)
            {
                return Result<OrderRequest>.Failure(parsed.Error);
            }

            erp = parsed.Value;
        }

        var receipt = new OrderReceipt(context.Adapter, orderId.Value, version.Value, context.Transaction, erp);
        var dispatch = new DispatchReference(context.MessageId, parts.TargetCode, parts.TargetMdmId, parts.OrderCode);
        return Result<OrderRequest>.Success(new OrderRequest(receipt, OrderAction.Upsert, message.Photo())
        {
            MessageId = context.MessageId,
            Dispatch = dispatch,
            SenderEmail = message.Dispatch?.SenderEmail,
        });
    }

    /// <summary>
    /// El envío de un mensaje que va a la DLQ, para su acuse <c>failed</c>: con su <c>ce_id</c> y su sistema destino, aunque la orden no sea
    /// válida. <c>null</c> si el mensaje no trae <c>dispatch.targetSystem</c>.
    /// </summary>
    public static DispatchReference? DispatchOf(ServiceOrderSent message, Guid messageId)
    {
        ArgumentNullException.ThrowIfNull(message);
        var target = message.Dispatch?.TargetSystem;
        return string.IsNullOrWhiteSpace(target?.Code)
            ? null
            : new DispatchReference(messageId, target.Code, target.MdmReferenceId, ServiceOrderSentPhoto.Text(message.SentOrder, "code"));
    }

    private sealed record Parts(string OrderId, string? OrderCode, long RequestVersion, int Sequence, string TargetCode, Guid TargetMdmId)
    {
        public static Parts? Of(ServiceOrderSent message)
        {
            var orderId = ServiceOrderSentPhoto.Text(message.SentOrder, "id");
            var version = ServiceOrderSentPhoto.Number(message.SentRequest, "version");
            var target = message.Dispatch?.TargetSystem;
            if (orderId is null || version is null || message.Dispatch is null || string.IsNullOrWhiteSpace(target?.Code))
            {
                return null;
            }

            return new Parts(orderId, ServiceOrderSentPhoto.Text(message.SentOrder, "code"), version.Value, message.Dispatch.Sequence, target.Code, target.MdmReferenceId);
        }
    }
}

/// <summary>Lo que el consumo aporta a la solicitud: el adaptador y el localizador adoptado.</summary>
/// <param name="Adapter">Adaptador del grupo de consumo.</param>
/// <param name="Transaction">Localizador adoptado de la entrada.</param>
/// <param name="MessageId">Identificador del mensaje (<c>ce_id</c>).</param>
public sealed record OrderReceiptContext(AdapterCode Adapter, TransactionId Transaction, Guid MessageId);
