using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Translation;

/// <summary>
/// La carga de la orden: los contenedores a mover manifestados en la OTR, una línea por tipo y clase de contenedor (por ejemplo,
/// contenedores de 20', cantidad 3). Un contenedor vacío y uno lleno son cargas distintas: el tramo que lleva el vacío usa
/// <see cref="Empty"/> y el que lleva el lleno, <see cref="Full"/>. LOGAWARE exige que, por nombre, la suma de cantidad, peso y volumen
/// de <c>planes[].cargas[]</c> sea la de <c>cargas[]</c> (rechazo real en UNITST: «La cantidad distribuida de … no coincide de la
/// cantidad total de la carga.»); por eso la cabecera no se arma aparte: <see cref="ForHeader"/> la suma de los tramos.
/// </summary>
public static class CargoLines
{
    /// <summary>Prefijo del nombre de una línea de contenedores (el seguimiento F-043 dice «Contenedor XXX»).</summary>
    public const string ContainerNamePrefix = "Contenedor";

    /// <summary>Sufijo del contenedor vacío. Sin tilde a propósito: es el texto que LOGAWARE aceptó en UNITST.</summary>
    public const string EmptySuffix = "Vacio";

    /// <summary>Sufijo del contenedor lleno.</summary>
    public const string FullSuffix = "Lleno";

    /// <summary>Largo máximo de <c>dctoRef</c> en la carga (STRING 20, F-044).</summary>
    public const int DocumentReferenceMax = 20;

    /// <summary>Los contenedores vacíos de la orden, para un tramo (<c>planes[].cargas[]</c>).</summary>
    public static IReadOnlyList<Ort06LegCargo> Empty(HomologatedOrder order) => ForLeg(order, EmptySuffix, line => line.EmptyWeightKg);

    /// <summary>Los contenedores llenos de la orden, para un tramo (<c>planes[].cargas[]</c>).</summary>
    public static IReadOnlyList<Ort06LegCargo> Full(HomologatedOrder order) => ForLeg(order, FullSuffix, line => line.WeightKg);

    /// <summary>Las líneas de la cabecera (<c>cargas[]</c>): lo repartido en los tramos, sumado por nombre.</summary>
    public static IReadOnlyList<Ort06Cargo> ForHeader(HomologatedOrder order, IReadOnlyList<Ort06Leg> plan)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(plan);
        var reference = FitsReference(order.Booking) ? order.Booking : null;
        return [.. plan.SelectMany(leg => leg.Cargo).GroupBy(cargo => cargo.Name, StringComparer.Ordinal).Select(same => new Ort06Cargo
        {
            Name = same.Key, DocumentReference = reference, UnitName = order.UnitName,
            Quantity = same.Sum(cargo => cargo.Quantity), Weight = same.Sum(cargo => cargo.Weight), Volume = same.Sum(cargo => cargo.Volume),
        })];
    }

    // LOGAWARE empareja la carga por nombre: dos líneas del mismo tipo viajan como una sola, sumada.
    private static IReadOnlyList<Ort06LegCargo> ForLeg(HomologatedOrder order, string suffix, Func<CargoLine, decimal> weight)
    {
        ArgumentNullException.ThrowIfNull(order);
        return [.. order.Lines.GroupBy(line => line.IsoType, StringComparer.Ordinal).Select(same => new Ort06LegCargo
        {
            Name = $"{ContainerNamePrefix} {same.Key} {suffix}",
            Quantity = same.Sum(line => line.Quantity), Weight = same.Sum(weight), Volume = same.Sum(line => line.VolumeM3),
        })];
    }

    private static bool FitsReference(string? booking) => booking is { Length: > 0 and <= DocumentReferenceMax };
}
