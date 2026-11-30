using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06;

/// <summary>
/// Puerto «verificar con el tercero» de ORT-06 (R-09, RF-XMS-003, CA-XMS-005): el RUC debe existir en LOGAWARE (CLI-01,
/// <c>LGW-CLI-01</c>) antes de enviar la orden. Va después de validar y homologar, para no gastar llamadas en vano. La anulación
/// no lo repite: el cliente ya existía al dar de alta la orden.
/// </summary>
public sealed class Ort06Prechecker(ICustomerDirectory customers) : IProviderPrecheck
{
    /// <summary>Error de un cliente que no existe en LOGAWARE; no lleva el RUC (puede ser de una persona natural, S-34).</summary>
    public static readonly Error CustomerNotFound = new("ort06.customer.not_found", "El RUC del cliente no existe en LOGAWARE (CLI-01): se da de alta antes de enviar la orden.");

    /// <inheritdoc />
    public async Task<Result<OrderRequest>> CheckAsync(OrderRequest request, ProviderSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(session);
        if (request.Action == OrderAction.Cancel)
        {
            return Result<OrderRequest>.Success(request);
        }

        var order = HomologatedOrderReader.Read(request);
        if (order is null)
        {
            return Result<OrderRequest>.Failure(UpsertTranslation.Unreadable);
        }

        var exists = await customers.ExistsAsync(order.CustomerRuc, session, cancellationToken).ConfigureAwait(false);
        return exists ? Result<OrderRequest>.Success(request) : Result<OrderRequest>.Failure(CustomerNotFound);
    }
}
