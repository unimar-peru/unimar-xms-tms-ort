using Unimar.Xms.Adapters.Common.Validation;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06;

/// <summary>Los directorios de LOGAWARE con que se comprueban los terceros antes de enviar la orden.</summary>
/// <param name="Customers">CLI-01 (<c>LGW-CLI-01</c>).</param>
/// <param name="Carriers">PRO-01 (<c>LGW-PRO-01</c>).</param>
public sealed record Ort06Directories(ICustomerDirectory Customers, ICarrierDirectory Carriers);

/// <summary>
/// Puerto «verificar con el tercero» de ORT-06 (R-09, RF-XMS-003, CA-XMS-005, D-061): el cliente y el transportista deben existir
/// en LOGAWARE antes de enviar la orden; ni el mapeo ni el RUC de SIL se dan por buenos. El cliente se comprueba por CLI-01
/// (<c>LGW-CLI-01</c>) y el transportista, si la orden lo trae, por la consulta de proveedores PRO-01 (<c>LGW-PRO-01</c>), ambos con el
/// documento que viaja. XMS no crea clientes en LOGAWARE: el rechazo pide su alta. Va después de validar y homologar, para no gastar
/// llamadas en vano. La anulación no lo repite: el cliente ya existía al dar de alta la orden. Los rechazos citan el código o el RUC de
/// SIL, nunca el documento de una fila (S-34).
/// </summary>
public sealed class Ort06Prechecker(Ort06Directories directories) : IProviderPrecheck
{
    /// <summary>Código del rechazo de un cliente que no existe en LOGAWARE.</summary>
    public const string CustomerNotFoundCode = "ort06.customer.not_found";

    /// <summary>Código del rechazo de un transportista mapeado que no existe en LOGAWARE.</summary>
    public const string CarrierNotFoundCode = "ort06.carrier.not_found";

    /// <summary>Error de un cliente cuyo RUC no existe en LOGAWARE; cita la llave de SIL y no el RUC de una fila (S-34).</summary>
    public static Error CustomerNotFound(PartyKey key) => new(
        CustomerNotFoundCode,
        $"El cliente con {Ort06PartyResolver.Describe(key)} no existe en LOGAWARE (CLI-01): hay que dar de alta al cliente en LOGAWARE y reenviar la orden. Si tiene mapeo en XMS, revise también que su RUC sea el correcto.",
        Ort06Specifications.CustomerField);

    /// <summary>Error de un transportista cuyo documento mapeado no existe en LOGAWARE; cita la llave de SIL y no el documento (S-34).</summary>
    public static Error CarrierNotFound(PartyKey key) => new(
        CarrierNotFoundCode,
        $"El transportista con {Ort06PartyResolver.Describe(key)} está mapeado a un documento que no existe en LOGAWARE como proveedor (PRO-01): se corrige el mapeo de XMS o se da de alta en LOGAWARE antes de enviar la orden.",
        Ort06Specifications.CarrierField);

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

        var errors = new List<Error>();
        if (!await directories.Customers.ExistsAsync(order.CustomerRuc, session, cancellationToken).ConfigureAwait(false))
        {
            errors.Add(CustomerNotFound(order.CustomerKey));
        }

        if (order is { CarrierDocument: { } carrier, CarrierKey: { } carrierKey }
            && !await directories.Carriers.ExistsAsync(carrier, session, cancellationToken).ConfigureAwait(false))
        {
            errors.Add(CarrierNotFound(carrierKey));
        }

        return errors.Count == 0 ? Result<OrderRequest>.Success(request) : Result<OrderRequest>.Failure(ErrorSummary.Combine(errors));
    }
}
