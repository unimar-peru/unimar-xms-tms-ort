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
/// Puerto «homologar» de ORT-06 (R-07, R-08, RF-XMS-004): traduce los códigos de SIL con las tablas de equivalencia de XMS y
/// toma los datos de lugar de la proyección de MDM (D-011). Si falta alguna equivalencia, la orden no se envía y el rechazo dice
/// cuál (CA-XMS-006): nunca viaja un nombre sin homologar. Deja la orden resuelta como el <c>data</c> de la solicitud.
/// </summary>
public sealed class Ort06Homologator(IEquivalenceCatalog catalog, ILocationDirectory locations, Ort06Options options) : IOrderHomologator
{
    private const string DefaultUnit = "CONTENEDOR";

    /// <inheritdoc />
    public async Task<Result<OrderRequest>> HomologateAsync(OrderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Action == OrderAction.Cancel)
        {
            return Result<OrderRequest>.Success(request);
        }

        var data = Ort06OrderDataReader.Read(request);
        if (data.IsFailure)
        {
            return Result<OrderRequest>.Failure(data.Error);
        }

        var adapter = request.Adapter;
        var catalogs = await catalog.ResolveAsync(adapter, Requests(data.Value), cancellationToken).ConfigureAwait(false);
        var places = await locations.ResolveAsync(PlaceCodes(data.Value), cancellationToken).ConfigureAwait(false);
        var resolved = Resolve(data.Value, catalogs, places);
        if (resolved.IsFailure)
        {
            return Result<OrderRequest>.Failure(resolved.Error);
        }

        var input = new Ort06Input(request.Receipt.ErpCodigo!.Value, data.Value, options);
        var order = HomologatedOrderBuilder.Build(input, resolved.Value);
        var json = JsonSerializer.SerializeToElement(order, Ort06OrderDataReader.Options);
        return Result<OrderRequest>.Success(request with { Data = json });
    }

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

    private static Result<ResolvedCatalogs> Resolve(Ort06OrderData data, EquivalenceSet catalogs, IReadOnlyDictionary<string, LocationDetail> places)
    {
        var missing = new List<Error>();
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

        var resolved = new ResolvedCatalogs(type!, category!, service, unit!, costCenter!, new TripPlaces(depot!, plant!, terminal!));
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
