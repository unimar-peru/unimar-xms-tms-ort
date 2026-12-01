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
/// <param name="VolumeM3">Volumen de la línea en m³.</param>
public sealed record CargoLine(string IsoType, int Quantity, decimal WeightKg, decimal VolumeM3);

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

    /// <summary>Documento del transportista (<c>transportistaDctoIdentidadNumero</c>), si SIL lo informa (propuesta).</summary>
    public string? CarrierDocument { get; init; }

    /// <summary>Temperatura en °C; solo con carga refrigerada y una temperatura numérica.</summary>
    public decimal? Temperature { get; init; }

    /// <summary>Objeto <c>presupuesto</c> configurado; <c>null</c> si no hay nada que enviar.</summary>
    public Translation.Ort06Budget? Budget { get; init; }

    /// <summary>Booking normalizado.</summary>
    public string? Booking { get; init; }

    /// <summary>Expediente normalizado.</summary>
    public string? Expedient { get; init; }

    /// <summary>RUC del cliente.</summary>
    public required string CustomerRuc { get; init; }

    /// <summary>Contacto del cliente.</summary>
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

    /// <summary>Datos marítimos.</summary>
    public Ort06Maritime? Maritime { get; init; }

    /// <summary>Condiciones reefer.</summary>
    public Ort06Reefer? Reefer { get; init; }
}
