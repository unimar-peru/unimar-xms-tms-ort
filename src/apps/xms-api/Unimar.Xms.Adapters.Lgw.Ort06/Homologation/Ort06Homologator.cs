using System.Text.Json;
using Unimar.Xms.Adapters.Common.Validation;
using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

/// <summary>
/// Puerto «homologar» de ORT-06 (R-07, R-08, RF-XMS-004): traduce los códigos de SIL con las tablas de equivalencia de XMS, mapea el
/// cliente y el transportista con sus tablas propias de XMS (D-061) y toma los datos de lugar de la proyección de MDM (D-011). Si falta
/// alguna equivalencia o mapeo, la orden no se envía y el rechazo dice cuál (CA-XMS-006): nunca viaja un nombre ni un documento sin
/// homologar. Deja la orden resuelta como el <c>data</c> de la solicitud. La anulación solo mapea el cliente:
/// <c>clienteDctoIdentidadNumero</c> es obligatorio en el «C» y debe ser el documento de LOGAWARE, no el RUC de SIL.
/// </summary>
public sealed class Ort06Homologator(Ort06Sources sources, Ort06Options options) : IOrderHomologator
{
    private const string DefaultUnit = "CONTENEDOR";
    private readonly Ort06PartyResolver _parties = new(sources.Parties);

    /// <inheritdoc />
    public async Task<Result<OrderRequest>> HomologateAsync(OrderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var data = Ort06OrderDataReader.Read(request);
        if (data.IsFailure)
        {
            return Result<OrderRequest>.Failure(data.Error);
        }

        return request.Action == OrderAction.Cancel
            ? await CancellationAsync(request, data.Value, cancellationToken).ConfigureAwait(false)
            : await UpsertAsync(request, data.Value, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<OrderRequest>> UpsertAsync(OrderRequest request, Ort06OrderData data, CancellationToken cancellationToken)
    {
        var adapter = request.Adapter;
        var catalogs = await sources.Catalog.ResolveAsync(adapter, Requests(data), cancellationToken).ConfigureAwait(false);
        var places = await sources.Locations.ResolveAsync(PlaceCodes(data), cancellationToken).ConfigureAwait(false);
        var customer = await _parties.FindAsync(adapter, CustomerOf(data), cancellationToken).ConfigureAwait(false);
        var carrier = data.Carrier is null ? null : await _parties.FindAsync(adapter, CarrierOf(data.Carrier), cancellationToken).ConfigureAwait(false);
        var resolved = Resolve(data, new Lookups(catalogs, places, customer, carrier));
        if (resolved.IsFailure)
        {
            return Result<OrderRequest>.Failure(resolved.Error);
        }

        var input = new Ort06Input(request.Receipt.ErpCodigo!.Value, data, options);
        var order = HomologatedOrderBuilder.Build(input, resolved.Value);
        var json = JsonSerializer.SerializeToElement(order, Ort06OrderDataReader.Options);
        return Result<OrderRequest>.Success(request with { Data = json });
    }

    // La anulación no homologa catálogos ni lugares: solo el cliente, porque clienteDctoIdentidadNumero es obligatorio en el «C».
    private async Task<Result<OrderRequest>> CancellationAsync(OrderRequest request, Ort06OrderData data, CancellationToken cancellationToken)
    {
        var lookup = await _parties.FindAsync(request.Adapter, CustomerOf(data), cancellationToken).ConfigureAwait(false);
        var missing = new List<Error>();
        var customer = Ort06PartyResolver.Resolve(missing, lookup);
        if (customer is null)
        {
            return Result<OrderRequest>.Failure(ErrorSummary.Combine(missing));
        }

        var limits = HomologationLimits.Check(new ResolvedParties(customer, null));
        if (limits.Count > 0)
        {
            return Result<OrderRequest>.Failure(ErrorSummary.Combine(limits));
        }

        var cancellation = new HomologatedCancellation
        {
            CustomerKey = customer.Key,
            CustomerDocument = customer.Mapping.TargetDocument,
            CancelReason = data.CancelReason,
        };
        return Result<OrderRequest>.Success(request with { Data = JsonSerializer.SerializeToElement(cancellation, Ort06OrderDataReader.Options) });
    }

    private static PartyLookup CustomerOf(Ort06OrderData data) =>
        new(PartyKind.Customer, PartyKey.Of(data.Customer?.Code, data.Customer?.Ruc), null);

    private static PartyLookup CarrierOf(Ort06Carrier carrier) =>
        new(PartyKind.Carrier, PartyKey.Of(carrier.Code, carrier.Ruc), null);

    private static List<EquivalenceRequest> Requests(Ort06OrderData data)
    {
        var requests = new List<EquivalenceRequest>
        {
            new(EquivalenceKind.CargoType, data.CargoType!),
            new(EquivalenceKind.CargoCategory, data.CargoCategory!),
            new(EquivalenceKind.Unit, data.Unit ?? DefaultUnit),
            new(EquivalenceKind.CostCenter, data.CostCenter!),
        };
        if (!string.IsNullOrWhiteSpace(data.ServiceType))
        {
            requests.Add(new EquivalenceRequest(EquivalenceKind.ServiceType, data.ServiceType));
        }

        return requests;
    }

    private static string[] PlaceCodes(Ort06OrderData data) => [data.Places!.TemporaryDepot!, data.Places.FillingPlace!, data.Places.Port!];

    private static Result<ResolvedCatalogs> Resolve(Ort06OrderData data, Lookups found)
    {
        var missing = new List<Error>();
        var customer = Ort06PartyResolver.Resolve(missing, found.Customer);
        var carrier = found.Carrier is null ? null : Ort06PartyResolver.Resolve(missing, found.Carrier);
        var catalogs = found.Catalogs;
        var places = found.Places;
        var type = Find(missing, catalogs, new EquivalenceRequest(EquivalenceKind.CargoType, data.CargoType!));
        var category = Find(missing, catalogs, new EquivalenceRequest(EquivalenceKind.CargoCategory, data.CargoCategory!));
        var unit = Find(missing, catalogs, new EquivalenceRequest(EquivalenceKind.Unit, data.Unit ?? DefaultUnit));
        var costCenter = Find(missing, catalogs, new EquivalenceRequest(EquivalenceKind.CostCenter, data.CostCenter!));
        var service = string.IsNullOrWhiteSpace(data.ServiceType) ? null : Find(missing, catalogs, new EquivalenceRequest(EquivalenceKind.ServiceType, data.ServiceType));
        var depot = Place(missing, places, (data.Places!.TemporaryDepot!, "ubicaciones.depositoTemporal"));
        var plant = Place(missing, places, (data.Places.FillingPlace!, "ubicaciones.planta"));
        var terminal = Place(missing, places, (data.Places.Port!, "ubicaciones.terminal"));
        if (missing.Count > 0)
        {
            return Result<ResolvedCatalogs>.Failure(ErrorSummary.Combine(missing));
        }

        var resolved = new ResolvedCatalogs(type!, category!, service, unit!, costCenter!, new TripPlaces(depot!, plant!, terminal!))
        {
            Parties = new ResolvedParties(customer!, carrier),
        };
        var limits = HomologationLimits.Check(resolved);
        return limits.Count > 0 ? Result<ResolvedCatalogs>.Failure(ErrorSummary.Combine(limits)) : Result<ResolvedCatalogs>.Success(resolved);
    }

    private static Equivalence? Find(List<Error> missing, EquivalenceSet catalogs, EquivalenceRequest request)
    {
        var found = catalogs.Find(request.Kind, request.SilCode);
        if (found is null)
        {
            missing.Add(new Error("ort06.homologation.missing", $"Sin equivalencia de {Label(request.Kind)} para el código SIL «{QuotedValue.Of(request.SilCode)}».", FieldOf(request.Kind)));
        }

        return found;
    }

    private static LocationDetail? Place(List<Error> missing, IReadOnlyDictionary<string, LocationDetail> places, (string Code, string Field) place)
    {
        var (code, field) = place;
        var found = places.GetValueOrDefault(code);
        if (found is null)
        {
            missing.Add(new Error("ort06.location.missing", $"El lugar «{QuotedValue.Of(code)}» no está proyectado desde MDM: sin nombre, dirección ni UBIGEO no se envía.", field));
        }

        return found;
    }

    private static string FieldOf(EquivalenceKind kind) => kind switch
    {
        EquivalenceKind.CargoType => "tipoCarga",
        EquivalenceKind.CargoCategory => "categoriaCarga",
        EquivalenceKind.ServiceType => "tipoServicio",
        EquivalenceKind.Unit => "unidad",
        EquivalenceKind.CostCenter => "centroCosto",
        _ => kind.ToString(),
    };

    private static string Label(EquivalenceKind kind) => kind switch
    {
        EquivalenceKind.CargoType => "tipo de carga",
        EquivalenceKind.CargoCategory => "categoría de carga",
        EquivalenceKind.ServiceType => "tipo de servicio",
        EquivalenceKind.Unit => "unidad",
        EquivalenceKind.CostCenter => "centro de costo",
        _ => kind.ToString(),
    };
}

/// <summary>Las fuentes de la homologación de ORT-06: equivalencias de XMS, lugares de MDM y mapeos de terceros de XMS.</summary>
/// <param name="Catalog">Tablas de equivalencia (D-011).</param>
/// <param name="Locations">Proyección de lugares de MDM (D-011).</param>
/// <param name="Parties">Mapeos de cliente y transportista, una tabla por mapeo (D-061).</param>
public sealed record Ort06Sources(IEquivalenceCatalog Catalog, ILocationDirectory Locations, IPartyMappings Parties);

/// <summary>Lo encontrado para una orden en cada fuente.</summary>
/// <param name="Catalogs">Equivalencias.</param>
/// <param name="Places">Lugares.</param>
/// <param name="Customer">El cliente buscado.</param>
/// <param name="Carrier">El transportista buscado; <c>null</c> si la orden no lo trae.</param>
internal sealed record Lookups(
    EquivalenceSet Catalogs,
    IReadOnlyDictionary<string, LocationDetail> Places,
    PartyLookup Customer,
    PartyLookup? Carrier);
