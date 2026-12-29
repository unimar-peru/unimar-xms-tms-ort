using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

/// <summary>
/// Longitudes del PDF v3 sobre lo que sale de las tablas de equivalencia, de mapeo y de MDM (R-07, R-08, R-11): un valor que no cabe se
/// rechaza con el campo, nunca se trunca (el nombre y la dirección deben llegar exactos, CA-XMS-007). El documento del cliente,
/// venga de su mapeo o de SIL, debe ser un RUC válido (R-09, D-061). Los mensajes de los terceros citan la llave de SIL, nunca el documento
/// de una fila (S-34).
/// </summary>
public static class HomologationLimits
{
    /// <summary>Código y nombre de un catálogo en ORT-06.</summary>
    internal const int CatalogText = 20;

    /// <summary>Nombre de un lugar en ORT-06.</summary>
    internal const int PlaceName = 60;

    /// <summary>Dirección de un lugar en ORT-06.</summary>
    internal const int PlaceAddress = 200;

    /// <summary>UBIGEO de un lugar en ORT-06.</summary>
    internal const int PlaceUbigeo = 20;

    private const int CostCenterCode = 30;

    /// <summary>Los hallazgos de longitud de las equivalencias y los lugares de la orden.</summary>
    public static IReadOnlyList<Error> Check(ResolvedCatalogs resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        var errors = new List<Error>();
        Catalog(errors, resolved.CargoType, new Limit("tipo de carga", CatalogText));
        Catalog(errors, resolved.CargoCategory, new Limit("categoría de carga", CatalogText));
        Catalog(errors, resolved.Unit, new Limit("unidad", CatalogText));
        Catalog(errors, resolved.CostCenter, new Limit("centro de costo", CostCenterCode, CheckName: false));
        if (resolved.ServiceType is { } service)
        {
            Catalog(errors, service, new Limit("tipo de servicio", CatalogText, CheckCode: false));
        }

        Place(errors, resolved.Places.TemporaryDepot);
        Place(errors, resolved.Places.FillingPlace);
        Place(errors, resolved.Places.Port);
        errors.AddRange(Check(resolved.Parties));
        return errors;
    }

    /// <summary>
    /// Los hallazgos del cliente y del transportista: el documento del cliente cabe en 20 y es un RUC válido; el del transportista cabe en
    /// 20. Lo usa también la anulación, que solo resuelve el cliente.
    /// </summary>
    public static IReadOnlyList<Error> Check(ResolvedParties parties)
    {
        ArgumentNullException.ThrowIfNull(parties);
        var errors = new List<Error>();
        var customer = parties.Customer;
        if (customer.Mapped && customer.Document.Length > Ort06Limits.CustomerDocument)
        {
            errors.Add(new Error("ort06.contract.length", $"El documento mapeado del cliente con {Ort06PartyResolver.Describe(customer.Key)} excede {Ort06Limits.CustomerDocument} caracteres en LOGAWARE: se corrige el mapeo de XMS.", Ort06Specifications.CustomerField));
        }
        else if (!Ruc.IsValid(customer.Document))
        {
            var message = customer.Mapped
                ? $"El documento mapeado del cliente con {Ort06PartyResolver.Describe(customer.Key)} no es un RUC de 11 dígitos con dígito verificador válido: se corrige el mapeo de XMS."
                : $"El cliente con {Ort06PartyResolver.Describe(customer.Key)} no tiene un RUC de 11 dígitos con dígito verificador válido: se corrige el dato del cliente en SIL y se reenvía la orden.";
            errors.Add(new Error("ort06.customer.ruc.invalid", message, Ort06Specifications.CustomerField));
        }

        if (parties.Carrier is { } carrier && carrier.Document.Length > Ort06Limits.CarrierDocument)
        {
            errors.Add(new Error("ort06.contract.length", $"El documento mapeado del transportista con {Ort06PartyResolver.Describe(carrier.Key)} excede {Ort06Limits.CarrierDocument} caracteres en LOGAWARE: se corrige el mapeo de XMS.", Ort06Specifications.CarrierField));
        }

        return errors;
    }

    private static void Catalog(List<Error> errors, Equivalence value, Limit limit)
    {
        var tooLong = (limit.CheckCode && value.TargetCode.Length > limit.Max) || (limit.CheckName && value.TargetName.Length > limit.Max);
        if (tooLong)
        {
            errors.Add(new Error("ort06.contract.length", $"La equivalencia de {limit.Label} para «{QuotedValue.Of(value.SilCode)}» excede {limit.Max} caracteres en LOGAWARE."));
        }
    }

    private sealed record Limit(string Label, int Max, bool CheckCode = true, bool CheckName = true);

    private static void Place(List<Error> errors, LocationDetail place)
    {
        // Latitud, longitud y código ERP del lugar no viajan en ORT-06 (v0.2: «No soportado», D-052): no se miden.
        var tooLong = place.Name.Length > PlaceName || place.Address.Length > PlaceAddress || place.Ubigeo.Length > PlaceUbigeo;
        if (tooLong)
        {
            errors.Add(new Error("ort06.contract.length", $"Los datos del lugar «{QuotedValue.Of(place.Code)}» exceden las longitudes de ORT-06."));
        }
    }
}
