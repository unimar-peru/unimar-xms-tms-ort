using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Domain.Correlation;

/// <summary>Lo que XMS recibió de SIL sobre una orden: la entrada de la correlación (RF-XMS-014).</summary>
/// <param name="Adapter">Adaptador que procesa la orden.</param>
/// <param name="OrderId">Id de la orden en SIL.</param>
/// <param name="Version">Versión del mensaje.</param>
/// <param name="TransactionId">Localizador adoptado de la entrada.</param>
/// <param name="ErpCodigo">Código en el ERP del tercero, si el mensaje lo trae.</param>
public sealed record OrderReceipt(
    AdapterCode Adapter,
    OrderId OrderId,
    OrderVersion Version,
    TransactionId TransactionId,
    ErpCodigo? ErpCodigo);
