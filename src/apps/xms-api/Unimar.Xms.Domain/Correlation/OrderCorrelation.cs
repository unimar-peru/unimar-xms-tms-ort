using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Domain.Correlation;

/// <summary>Veredicto de la guardia de versión (RF-XMS-002).</summary>
public enum VersionVerdict
{
    /// <summary>La versión es posterior a la aplicada: se procesa.</summary>
    Newer = 0,

    /// <summary>La versión es igual o menor que la aplicada: se descarta sin efecto.</summary>
    Stale = 1,

    /// <summary>
    /// La versión es la misma que quedó «en curso» sin resultado (D-027): una reentrega la retoma. Es seguro repetir la llamada al
    /// tercero porque su clave (<c>erpCodigo</c>) es idempotente.
    /// </summary>
    Resume = 2,

    /// <summary>
    /// La orden ya fue anulada en el tercero (<see cref="CorrelationStatus.Cancelled"/>), estado final de la historia funcional XMS-001
    /// §10.2: cualquier versión posterior se descarta sin efecto y no se reenvía al tercero.
    /// </summary>
    Cancelled = 3,
}

/// <summary>
/// Correlación de una orden por adaptador (RF-XMS-014): <c>transactionId</c> ↔ <c>erpCodigo</c> ↔ n.° de ORT ↔ código del
/// adaptador, más la última versión aplicada, que es la guardia de versión. Una fila por (adaptador, orden). Es dato
/// propio de XMS: no tiene claves foráneas hacia otros contextos (UMS-087).
/// </summary>
public sealed class OrderCorrelation
{
    private OrderCorrelation()
    {
    }

    /// <summary>Identidad de la fila.</summary>
    public Guid Id { get; private set; }

    /// <summary>Adaptador (<c>unimar.adapter.code</c>).</summary>
    public AdapterCode Adapter { get; private set; } = null!;

    /// <summary>Id de la orden en SIL.</summary>
    public OrderId OrderId { get; private set; } = null!;

    /// <summary>Localizador de la última versión recibida.</summary>
    public TransactionId TransactionId { get; private set; } = null!;

    /// <summary>Código en el ERP del tercero, si se conoce.</summary>
    public ErpCodigo? ErpCodigo { get; private set; }

    /// <summary>Número que el tercero asignó a la orden (n.° de ORT), si la aceptó alguna vez.</summary>
    public string? OrtNumber { get; private set; }

    /// <summary>Última versión aplicada.</summary>
    public OrderVersion LastVersion { get; private set; } = null!;

    /// <summary>Estado de la última versión.</summary>
    public CorrelationStatus Status { get; private set; }

    /// <summary>Código del último rechazo, si lo hubo.</summary>
    public string? RejectionCode { get; private set; }

    /// <summary>Momento de la primera recepción.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Momento de la última modificación.</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Abre la correlación con la primera versión recibida de la orden.</summary>
    public static OrderCorrelation Open(OrderReceipt receipt, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return new OrderCorrelation
        {
            Id = Guid.NewGuid(),
            Adapter = receipt.Adapter,
            OrderId = receipt.OrderId,
            TransactionId = receipt.TransactionId,
            ErpCodigo = receipt.ErpCodigo,
            LastVersion = receipt.Version,
            Status = CorrelationStatus.Received,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    /// <summary>
    /// Guardia de versión: si la versión recibida es posterior, la aplica (queda «en curso») y devuelve
    /// <see cref="VersionVerdict.Newer"/>; si es la misma que quedó en curso sin resultado, la retoma y devuelve
    /// <see cref="VersionVerdict.Resume"/>; si es igual (ya resuelta) o menor, no cambia nada y devuelve
    /// <see cref="VersionVerdict.Stale"/>. Si la orden ya está anulada, no cambia nada y devuelve <see cref="VersionVerdict.Cancelled"/>.
    /// </summary>
    public VersionVerdict Receive(OrderReceipt receipt, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (Status == CorrelationStatus.Cancelled)
        {
            return VersionVerdict.Cancelled;
        }

        if (receipt.Version == LastVersion && Status == CorrelationStatus.Received)
        {
            TransactionId = receipt.TransactionId;
            ErpCodigo = receipt.ErpCodigo ?? ErpCodigo;
            UpdatedAt = now;
            return VersionVerdict.Resume;
        }

        if (!receipt.Version.IsNewerThan(LastVersion))
        {
            return VersionVerdict.Stale;
        }

        LastVersion = receipt.Version;
        TransactionId = receipt.TransactionId;
        ErpCodigo = receipt.ErpCodigo ?? ErpCodigo;
        Status = CorrelationStatus.Received;
        RejectionCode = null;
        UpdatedAt = now;
        return VersionVerdict.Newer;
    }

    /// <summary>Si la versión <paramref name="version"/> sigue «en curso»: es la vigente y aún no tiene resultado.</summary>
    public bool AwaitsResultOf(OrderVersion version) => Status == CorrelationStatus.Received && LastVersion == version;

    /// <summary>
    /// El tercero aceptó la versión y asignó <paramref name="ortNumber"/>. Si aceptó sin devolver número (B-15), se conserva el
    /// que ya había, si lo había: la aceptación cuenta igual.
    /// </summary>
    public void Accept(string? ortNumber, DateTimeOffset now)
    {
        OrtNumber = string.IsNullOrWhiteSpace(ortNumber) ? OrtNumber : ortNumber;
        Status = CorrelationStatus.Accepted;
        RejectionCode = null;
        UpdatedAt = now;
    }

    /// <summary>La versión fue rechazada con <paramref name="reasonCode"/>.</summary>
    public void Reject(string reasonCode, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonCode);
        Status = CorrelationStatus.Rejected;
        RejectionCode = reasonCode;
        UpdatedAt = now;
    }

    /// <summary>
    /// El tercero anuló la versión <paramref name="version"/>, que estaba aceptada (D-058): pasa a <see cref="CorrelationStatus.Cancelled"/>
    /// y conserva la ORT. Devuelve <c>false</c> sin cambiar nada si esa versión no es la aceptada vigente (ya anulada, o adelantada por
    /// una versión posterior mientras se llamaba al tercero): la anulación del tercero no debe fallar por ello.
    /// </summary>
    public bool Cancel(OrderVersion version, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (Status != CorrelationStatus.Accepted || LastVersion != version)
        {
            return false;
        }

        Status = CorrelationStatus.Cancelled;
        UpdatedAt = now;
        return true;
    }
}
