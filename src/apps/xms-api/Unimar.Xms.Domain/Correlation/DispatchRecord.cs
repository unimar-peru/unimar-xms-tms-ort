using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Domain.Correlation;

/// <summary>
/// Un envío recibido de SIL (D-058): su <c>ce_id</c>, la orden y la versión comparable que representa, el sistema destino y la foto con
/// la que llegó. Lo guarda la fase 1 la primera vez que se recibe; con él la anulación síncrona sabe qué orden anular, si fue la aceptada
/// y con qué datos (el RUC del mensaje «C»). Dato propio de XMS, sin claves foráneas hacia otros contextos (UMS-087).
/// </summary>
public sealed class DispatchRecord
{
    private DispatchRecord()
    {
    }

    /// <summary>El <c>ce_id</c> del <c>ServiceOrderSent</c>.</summary>
    public Guid DispatchId { get; private set; }

    /// <summary>Adaptador que atendió el envío.</summary>
    public AdapterCode Adapter { get; private set; } = null!;

    /// <summary>La orden.</summary>
    public OrderId OrderId { get; private set; } = null!;

    /// <summary>La versión comparable del envío.</summary>
    public OrderVersion Version { get; private set; } = null!;

    /// <summary>El «Número ERP».</summary>
    public ErpCodigo? ErpCodigo { get; private set; }

    /// <summary>Código del sistema destino.</summary>
    public string TargetSystemCode { get; private set; } = string.Empty;

    /// <summary>Id del sistema destino en MDM.</summary>
    public Guid TargetSystemMdmReferenceId { get; private set; }

    /// <summary>La foto del <c>ServiceOrderSent</c> (JSON), sin el correo de quien transfirió la orden.</summary>
    public string Photo { get; private set; } = string.Empty;

    /// <summary>Momento de la primera recepción.</summary>
    public DateTimeOffset ReceivedAt { get; private set; }

    /// <summary>Registra un envío: su <c>ce_id</c>, la recepción de la orden y el instante; el sistema destino; y la foto.</summary>
    public static DispatchRecord Receive(
        (Guid DispatchId, OrderReceipt Receipt, DateTimeOffset At) delivery, (string Code, Guid MdmReferenceId) target, string photo)
    {
        ArgumentNullException.ThrowIfNull(delivery.Receipt);
        ArgumentException.ThrowIfNullOrWhiteSpace(target.Code);
        ArgumentException.ThrowIfNullOrWhiteSpace(photo);
        return new DispatchRecord
        {
            DispatchId = delivery.DispatchId,
            Adapter = delivery.Receipt.Adapter,
            OrderId = delivery.Receipt.OrderId,
            Version = delivery.Receipt.Version,
            ErpCodigo = delivery.Receipt.ErpCodigo,
            TargetSystemCode = target.Code,
            TargetSystemMdmReferenceId = target.MdmReferenceId,
            Photo = photo,
            ReceivedAt = delivery.At,
        };
    }

    /// <summary>
    /// Si este envío es el que la correlación tiene como aceptado: la versión vigente, con desenlace «aceptada» o ya «anulada». Una
    /// anulación ya hecha sigue siendo anulable con otra clave: el tercero responde que ya estaba anulada (<c>200</c>, D-058).
    /// </summary>
    public bool IsAcceptedIn(OrderCorrelation? correlation) =>
        correlation is not null
        && correlation.Status is CorrelationStatus.Accepted or CorrelationStatus.Cancelled
        && correlation.LastVersion == Version;
}
