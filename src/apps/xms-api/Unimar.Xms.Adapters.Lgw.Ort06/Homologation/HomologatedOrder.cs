using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Application.Homologation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

/// <summary>Código y nombre de un catálogo de LOGAWARE.</summary>
/// <param name="Code">Código en LOGAWARE.</param>
/// <param name="Name">Nombre en LOGAWARE.</param>
public sealed record CodeName(string Code, string Name);

/// <summary>Una línea de carga ya resuelta: peso y volumen definitivos, declarados o estimados.</summary>
/// <param name="IsoType">Tipo y clase de contenedor (código ISO).</param>
/// <param name="Quantity">Cantidad de contenedores.</param>
/// <param name="WeightKg">Peso de la línea en kg.</param>
/// <param name="VolumeM3">Volumen de la línea en m³; el mismo vacío que lleno.</param>
/// <param name="EmptyWeightKg">Peso de la línea en kg con los contenedores vacíos; el mismo que lleno si no hay peso de vacío configurado.</param>
public sealed record CargoLine(string IsoType, int Quantity, decimal WeightKg, decimal VolumeM3, decimal EmptyWeightKg);

/// <summary>Una ventana horaria: inicio y fin como instantes.</summary>
/// <param name="Start">Inicio.</param>
/// <param name="End">Fin: el de SIL o el inicio más la tolerancia (R-06).</param>
public sealed record TimeWindow(DateTimeOffset Start, DateTimeOffset End);

/// <summary>Los tres lugares de los dos tramos, con sus datos exactos de MDM.</summary>
/// <param name="TemporaryDepot">Depósito temporal (recojo del tramo 1).</param>
/// <param name="FillingPlace">Lugar de llenado (entrega del tramo 1 y recojo del tramo 2).</param>
/// <param name="Port">Puerto de embarque con su institución portuaria (entrega del tramo 2).</param>
public sealed record TripPlaces(LocationDetail TemporaryDepot, LocationDetail FillingPlace, LocationDetail Port);

/// <summary>Las tres citas de los dos tramos como ventanas.</summary>
/// <param name="DepotPickup">Recojo en el depósito temporal.</param>
/// <param name="Filling">Llenado.</param>
/// <param name="PortEntry">Ingreso a puerto.</param>
public sealed record TripWindows(TimeWindow DepotPickup, TimeWindow Filling, TimeWindow PortEntry);

/// <summary>
/// La orden con todo resuelto (homologaciones, lugares, ventanas, pesos y valores por omisión): lo que el traductor mapea al
/// formato de ORT-06. Es la representación interna del ACL entre «homologar» y «traducir»; viaja como el <c>data</c> de la
/// solicitud y no sale del adaptador.
/// </summary>
public sealed record HomologatedOrder
{
    /// <summary>Clave de la orden en LOGAWARE.</summary>
    public required string ErpCodigo { get; init; }

    /// <summary>Tipo de operación y clase de carga: lo que mira la selección de la plantilla de tramos (D-052).</summary>
    public required OperationProfile Profile { get; init; }

    /// <summary>
    /// Documento del transportista (<c>transportistaDctoIdentidadNumero</c>) tal como LOGAWARE lo tiene registrado: sale del mapeo de XMS
    /// del transportista que SIL envía (D-061); sin transportista, no se envía.
    /// </summary>
    public string? CarrierDocument { get; init; }

    /// <summary>La llave de SIL del transportista (código o RUC de SIL): va en los rechazos en lugar del documento (S-34).</summary>
    public PartyKey? CarrierKey { get; init; }

    /// <summary>Temperatura en °C; solo con carga refrigerada y una temperatura numérica.</summary>
    public decimal? Temperature { get; init; }

    /// <summary>Objeto <c>presupuesto</c> configurado; <c>null</c> si no hay nada que enviar.</summary>
    public Translation.Ort06Budget? Budget { get; init; }

    /// <summary>Booking normalizado.</summary>
    public string? Booking { get; init; }

    /// <summary>Expediente normalizado.</summary>
    public string? Expedient { get; init; }

    /// <summary>RUC del cliente que viaja a LOGAWARE: el de su mapeo vigente en XMS o, sin él, el que envía SIL (D-061).</summary>
    public required string CustomerRuc { get; init; }

    /// <summary>La llave de SIL del cliente (código o RUC de SIL): va en los rechazos en lugar del documento (S-34).</summary>
    public required PartyKey CustomerKey { get; init; }

    /// <summary>Contacto de la cabecera (<see cref="HeaderContact"/>).</summary>
    public Ort06Contact? Contact { get; init; }

    /// <summary>Tipo de carga en LOGAWARE.</summary>
    public required CodeName CargoType { get; init; }

    /// <summary>Categoría de carga en LOGAWARE.</summary>
    public required CodeName CargoCategory { get; init; }

    /// <summary>Nombre del tipo de servicio en LOGAWARE, si lo hay.</summary>
    public string? ServiceTypeName { get; init; }

    /// <summary>Nombre de la unidad de cantidad en LOGAWARE.</summary>
    public required string UnitName { get; init; }

    /// <summary>Código del centro de costo en LOGAWARE.</summary>
    public required string CostCenterCode { get; init; }

    /// <summary>Prioridad.</summary>
    public required string Priority { get; init; }

    /// <summary>Modalidad (<c>ftlltl</c>).</summary>
    public required string Modality { get; init; }

    /// <summary>Valor de la carga en PEN.</summary>
    public required decimal CargoValue { get; init; }

    /// <summary>Si la carga es refrigerada.</summary>
    public bool Refrigerated { get; init; }

    /// <summary>Si la entrega es total en un viaje.</summary>
    public bool DeliveryInOneTrip { get; init; }

    /// <summary>Líneas de carga.</summary>
    public required IReadOnlyList<CargoLine> Lines { get; init; }

    /// <summary>Si algún peso se estimó (se marca en «Datos adicionales»).</summary>
    public bool WeightEstimated { get; init; }

    /// <summary>Lugares.</summary>
    public required TripPlaces Places { get; init; }

    /// <summary>Ventanas.</summary>
    public required TripWindows Windows { get; init; }

    /// <summary>Cut-off de carga, para «Datos adicionales».</summary>
    public DateTimeOffset? CutOff { get; init; }

    /// <summary>Observaciones.</summary>
    public string? Notes { get; init; }

    /// <summary>Los datos adicionales que se envían, por su clave (<c>dato01</c>…): los configurados.</summary>
    public IReadOnlyList<string> SentAdditionalData { get; init; } = Translation.AdditionalDataKeys.SentByDefault;

    /// <summary>Código de la aduana del puerto de embarque, como texto (<c>046</c>); sale de la configuración, no de SIL.</summary>
    public string? CustomsOffice { get; init; }

    /// <summary>Código del régimen aduanero del tipo de operación; sale de la configuración, no de SIL.</summary>
    public string? CustomsRegime { get; init; }

    /// <summary>Datos marítimos.</summary>
    public Ort06Maritime? Maritime { get; init; }

    /// <summary>Condiciones reefer.</summary>
    public Ort06Reefer? Reefer { get; init; }
}

/// <summary>
/// La anulación «C» homologada: la clave la pone la solicitud; aquí va el cliente ya resuelto (<c>clienteDctoIdentidadNumero</c> es
/// obligatorio en ORT-06 y sale de la misma regla que el alta, D-061) y el motivo. Viaja como el <c>data</c> de la solicitud y no sale del
/// adaptador.
/// </summary>
public sealed record HomologatedCancellation
{
    /// <summary>La llave de SIL del cliente (código o RUC de SIL).</summary>
    public required PartyKey CustomerKey { get; init; }

    /// <summary>Documento del cliente que viaja a LOGAWARE: el de su mapeo vigente en XMS o, sin él, el RUC de SIL.</summary>
    public required string CustomerDocument { get; init; }

    /// <summary>Motivo de la anulación, si lo hay.</summary>
    public string? CancelReason { get; init; }
}
