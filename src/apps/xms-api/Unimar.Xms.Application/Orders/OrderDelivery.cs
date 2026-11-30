using System.Text.Json.Serialization;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Application.Orders;

/// <summary>
/// Contrato de salida (D-009): XMS publica el resultado de cada orden en <c>xms.entrega-orden-transporte.evento</c>, con
/// clave = id de la orden y <c>ce_type</c> <c>xms.entrega-orden-transporte.aceptada</c> o <c>.rechazada</c>. El agregado
/// <c>entrega-orden-transporte</c> espera su fila en el catálogo de eventos de la suite (ADR-0249 D15).
/// </summary>
public static class OrderDeliveryContract
{
    /// <summary>Topic de salida.</summary>
    public const string Topic = "xms.entrega-orden-transporte.evento";

    /// <summary><c>ce_type</c> del acuse.</summary>
    public const string AcceptedType = "xms.entrega-orden-transporte.aceptada";

    /// <summary><c>ce_type</c> del rechazo.</summary>
    public const string RejectedType = "xms.entrega-orden-transporte.rechazada";
}

/// <summary>Cuerpo común del resultado; lleva el código del adaptador (<c>unimar.adapter.code</c>, propuesta D-006).</summary>
/// <param name="OrderId">Id de la orden (clave del mensaje).</param>
/// <param name="Version">Versión procesada.</param>
/// <param name="TransactionId">Localizador de la transacción.</param>
public abstract record OrderDeliveryEvent(string OrderId, long Version, string TransactionId)
{
    /// <summary>Código del adaptador.</summary>
    public required string AdapterCode { get; init; }

    /// <summary>Familia del adaptador.</summary>
    public required string AdapterFamily { get; init; }

    /// <summary>Sistema del adaptador.</summary>
    public required string AdapterSystem { get; init; }

    /// <summary>Código en el ERP del tercero, si se conoce.</summary>
    public string? ErpCodigo { get; init; }

    /// <summary>Momento del resultado.</summary>
    public required DateTimeOffset OccurredAt { get; init; }
}

/// <summary>La orden fue aceptada por el tercero.</summary>
/// <param name="OrderId">Id de la orden.</param>
/// <param name="Version">Versión procesada.</param>
/// <param name="TransactionId">Localizador.</param>
public sealed record OrderDeliveryAccepted(string OrderId, long Version, string TransactionId) : OrderDeliveryEvent(OrderId, Version, TransactionId)
{
    /// <summary>Número de la orden en el tercero (n.° de ORT); vacío si el tercero aceptó sin devolverlo (B-15, se alerta a soporte).</summary>
    public required string? OrtNumber { get; init; }
}

/// <summary>La orden fue rechazada.</summary>
/// <param name="OrderId">Id de la orden.</param>
/// <param name="Version">Versión procesada.</param>
/// <param name="TransactionId">Localizador.</param>
public sealed record OrderDeliveryRejected(string OrderId, long Version, string TransactionId) : OrderDeliveryEvent(OrderId, Version, TransactionId)
{
    /// <summary>Código estable del motivo.</summary>
    public required string ReasonCode { get; init; }

    /// <summary>Motivo legible.</summary>
    public required string Reason { get; init; }

    /// <summary>
    /// Quién rechazó: <c>xms-validation</c>, <c>xms-homologation</c> o <c>provider</c> (valores cerrados). Contrato con SIL:
    /// <b>propuesta</b> (D-009, SP-XMS-01).
    /// </summary>
    public required string Origin { get; init; }

    /// <summary>Todos los errores de la orden, no solo el primero; <see cref="ReasonCode"/> y <see cref="Reason"/> se conservan.</summary>
    public required IReadOnlyList<DeliveryError> Errors { get; init; }
}

/// <summary>Un error del rechazo tal como viaja a SIL: sin datos personales ni secretos (S-34).</summary>
/// <param name="Code">Código estable del error.</param>
/// <param name="Field">Dato al que se refiere, si es uno solo; se omite del JSON si no hay.</param>
/// <param name="Message">Mensaje legible.</param>
public sealed record DeliveryError(string Code, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Field, string Message);

/// <summary>Arma el evento de resultado a partir de la solicitud y su desenlace.</summary>
public static class OrderDeliveryFactory
{
    /// <summary>El evento que corresponde al desenlace.</summary>
    public static OrderDeliveryEvent From(OrderRequest request, IOrderOutcome outcome, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(outcome);
        var receipt = request.Receipt;
        var adapter = receipt.Adapter;
        var orderId = receipt.OrderId.Value;
        var version = receipt.Version.Value;
        var tx = receipt.TransactionId.Value;
        var erp = receipt.ErpCodigo?.Value;
        return outcome switch
        {
            OrderAccepted accepted => new OrderDeliveryAccepted(orderId, version, tx)
            {
                AdapterCode = adapter.ToString(), AdapterFamily = adapter.FamilyGroup, AdapterSystem = adapter.System,
                ErpCodigo = erp, OccurredAt = now, OrtNumber = accepted.OrtNumber,
            },
            OrderRejected rejected => new OrderDeliveryRejected(orderId, version, tx)
            {
                AdapterCode = adapter.ToString(), AdapterFamily = adapter.FamilyGroup, AdapterSystem = adapter.System,
                ErpCodigo = erp, OccurredAt = now, ReasonCode = rejected.Code, Reason = rejected.Reason, Origin = rejected.Origin.Wire(),
                Errors = [.. rejected.Errors.Select(error => new DeliveryError(error.Code, error.Field, error.Message))],
            },
            _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Desenlace desconocido."),
        };
    }
}
