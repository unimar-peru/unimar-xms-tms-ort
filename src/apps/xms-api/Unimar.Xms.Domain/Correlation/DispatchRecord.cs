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

    /// <summary>La foto del <c>ServiceOrderSent</c> (JSON), tal como llegó.</summary>
    public string Photo { get; private set; } = string.Empty;

    /// <summary>Momento de la primera recepción.</summary>
    public DateTimeOffset ReceivedAt { get; private set; }

    /// <summary>Registra un envío.</summary>
    public static DispatchRecord Receive(DispatchFacts facts, string photo, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentException.ThrowIfNullOrWhiteSpace(photo);
        return new DispatchRecord
        {
            DispatchId = facts.DispatchId,
            Adapter = facts.Receipt.Adapter,
            OrderId = facts.Receipt.OrderId,
            Version = facts.Receipt.Version,
            ErpCodigo = facts.Receipt.ErpCodigo,
            TargetSystemCode = facts.TargetSystemCode,
            TargetSystemMdmReferenceId = facts.TargetSystemMdmReferenceId,
            Photo = photo,
            ReceivedAt = now,
        };
    }

    /// <summary>Si este envío es el que la correlación tiene como aceptado: la versión vigente, con desenlace «aceptada».</summary>
    public bool IsAcceptedIn(OrderCorrelation? correlation) =>
        correlation is not null && correlation.Status == CorrelationStatus.Accepted && correlation.LastVersion == Version;
}

/// <summary>Lo que identifica un envío al registrarlo.</summary>
/// <param name="DispatchId">El <c>ce_id</c>.</param>
/// <param name="Receipt">La recepción de la orden.</param>
/// <param name="TargetSystemCode">Código del sistema destino.</param>
/// <param name="TargetSystemMdmReferenceId">Id del sistema destino en MDM.</param>
public sealed record DispatchFacts(Guid DispatchId, OrderReceipt Receipt, string TargetSystemCode, Guid TargetSystemMdmReferenceId);
