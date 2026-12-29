using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Application.Homologation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

/// <summary>Las equivalencias, los lugares y los terceros ya resueltos de una orden.</summary>
/// <param name="CargoType">Tipo de carga.</param>
/// <param name="CargoCategory">Categoría de carga.</param>
/// <param name="ServiceType">Tipo de servicio, si la orden lo trae.</param>
/// <param name="Unit">Unidad de cantidad.</param>
/// <param name="CostCenter">Centro de costo.</param>
/// <param name="Places">Los tres lugares.</param>
public sealed record ResolvedCatalogs(
    Equivalence CargoType,
    Equivalence CargoCategory,
    Equivalence? ServiceType,
    Equivalence Unit,
    Equivalence CostCenter,
    TripPlaces Places)
{
    /// <summary>El cliente y, si SIL lo envía, el transportista, con el documento que viaja a LOGAWARE (D-061).</summary>
    public required ResolvedParties Parties { get; init; }
}

/// <summary>Arma la <see cref="HomologatedOrder"/>: aplica normalización, valores por omisión, estimación de peso y volumen y ventanas.</summary>
public static class HomologatedOrderBuilder
{
    private const int Decimals = 2;

    /// <summary>Construye la orden resuelta; los datos ya pasaron la validación previa.</summary>
    public static HomologatedOrder Build(Ort06Input input, ResolvedCatalogs resolved)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(resolved);
        var data = input.Data;
        var options = input.Options;
        var lines = Lines(data, options);
        var refrigerated = data.Refrigerated ?? false;
        return Identity(input, resolved, lines) with
        {
            Profile = ProfileOf(data),
            CarrierDocument = resolved.Parties.Carrier?.Document,
            CarrierKey = resolved.Parties.Carrier?.Key,
            Temperature = Ort06Temperature.ToSend(refrigerated, data.Reefer?.Temperature),
            Budget = options.Budget is { IsEmpty: false } budget ? budget : null,
            Refrigerated = refrigerated,
            CutOff = data.Appointments!.CutOff,
            Notes = TextNormalizer.Clean(data.Notes),
            CancelReason = TextNormalizer.Clean(data.CancelReason),
            SentAdditionalData = options.AdditionalDataToSend,
            CustomsOffice = options.CustomsOfficeOf(data.Maritime?.PortOfLoading),
            CustomsRegime = options.CustomsRegimeOf(data.OperationType),
            Maritime = data.Maritime,
            Reefer = data.Reefer,
        };
    }

    /// <summary>El perfil que decide la plantilla: el tipo de operación en mayúsculas y la clase de carga que la orden declara.</summary>
    public static OperationProfile ProfileOf(Ort06OrderData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var cargo = data.Containers is { Count: > 0 } ? CargoClass.Containers : CargoClass.Unspecified;
        return new OperationProfile(TextNormalizer.Upper(data.OperationType), cargo);
    }

    private static HomologatedOrder Identity(Ort06Input input, ResolvedCatalogs resolved, List<(CargoLine Line, bool Estimated)> lines)
    {
        var data = input.Data;
        var options = input.Options;
        return new HomologatedOrder
        {
            ErpCodigo = input.ErpCodigo,
            Profile = ProfileOf(data),
            Booking = TextNormalizer.Upper(data.Booking),
            Expedient = TextNormalizer.Upper(data.Expedient),
            CustomerRuc = resolved.Parties.Customer.Document,
            CustomerKey = resolved.Parties.Customer.Key,
            Contact = HeaderContact.Of(data, input.SenderEmail, options.DefaultContact),
            CargoType = new CodeName(resolved.CargoType.TargetCode, resolved.CargoType.TargetName),
            CargoCategory = new CodeName(resolved.CargoCategory.TargetCode, resolved.CargoCategory.TargetName),
            ServiceTypeName = resolved.ServiceType?.TargetName,
            UnitName = resolved.Unit.TargetName,
            CostCenterCode = resolved.CostCenter.TargetCode,
            Priority = (TextNormalizer.Upper(data.Priority) ?? options.Defaults.Priority).ToUpperInvariant(),
            Modality = options.ModalityOf(data.ShipmentType),
            CargoValue = Math.Round(data.CargoValue ?? options.Defaults.CargoValue, Decimals, MidpointRounding.AwayFromZero),
            DeliveryInOneTrip = options.Defaults.DeliveryInOneTrip,
            Lines = lines.Select(line => line.Line).ToList(),
            WeightEstimated = lines.Any(line => line.Estimated),
            Places = resolved.Places,
            Windows = Windows(data.Appointments!, options.WindowTolerance),
        };
    }

    private static List<(CargoLine Line, bool Estimated)> Lines(Ort06OrderData data, Ort06Options options) =>
    [
        .. data.Containers!.Select(line =>
        {
            var iso = TextNormalizer.Upper(line.IsoType)!;
            var spec = options.SpecOf(iso);
            var quantity = line.Quantity!.Value;
            var weight = line.WeightKg ?? spec!.EstimatedWeightKg!.Value * quantity;
            var volume = line.VolumeM3 ?? spec!.NominalVolumeM3 * quantity;
            var emptyWeight = spec?.EmptyWeightKg * quantity ?? weight;
            return (new CargoLine(iso, quantity, Rounded(weight), Rounded(volume), Rounded(emptyWeight)), line.WeightKg is null);
        }),
    ];

    private static decimal Rounded(decimal value) => Math.Round(value, Decimals, MidpointRounding.AwayFromZero);

    private static TripWindows Windows(Ort06Appointments citas, TimeSpan tolerance) =>
        new(Window(citas.DepotPickup!, tolerance), Window(citas.Filling!, tolerance), Window(citas.PortEntry!, tolerance));

    private static TimeWindow Window(Ort06Window window, TimeSpan tolerance)
    {
        var start = window.Start!.Value;
        return new TimeWindow(start, window.End ?? start + tolerance);
    }
}

/// <summary>Lo que el homologador toma de la solicitud: la clave, los datos de SIL y la configuración.</summary>
/// <param name="ErpCodigo">Clave de la orden.</param>
/// <param name="Data">Datos de SIL.</param>
/// <param name="Options">Configuración de ORT-06.</param>
public sealed record Ort06Input(string ErpCodigo, Ort06OrderData Data, Ort06Options Options)
{
    /// <summary>Correo de quien transfiere o anula la orden en SIL, si llegó.</summary>
    public string? SenderEmail { get; init; }
}
