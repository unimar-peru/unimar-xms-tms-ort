using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Translation;

/// <summary>
/// La carga de la orden: los contenedores a mover manifestados en la OTR, una línea por tipo y clase de contenedor (por ejemplo,
/// contenedores de 20', cantidad 3). Es común a toda plantilla (D-052): <c>carga[]</c> de la cabecera y <c>plan[].cargas[]</c> de cada
/// tramo llevan las mismas líneas, sin distinguir «Lleno» de «Vacío» (R-04, ajuste propuesto G-023).
/// </summary>
public static class CargoLines
{
    /// <summary>Prefijo del nombre de una línea de contenedores (el seguimiento F-043 dice «Contenedor XXX»).</summary>
    public const string ContainerNamePrefix = "Contenedor";

    /// <summary>Largo máximo de <c>dctoRef</c> en la carga (STRING 20, F-044).</summary>
    public const int DocumentReferenceMax = 20;

    /// <summary>Las líneas de la cabecera (<c>carga[]</c>).</summary>
    public static IReadOnlyList<Ort06Cargo> ForHeader(HomologatedOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var reference = FitsReference(order.Booking) ? order.Booking : null;
        return [.. order.Lines.Select(line => new Ort06Cargo
        {
            Name = Name(line), DocumentReference = reference, UnitName = order.UnitName, Quantity = line.Quantity, Weight = line.WeightKg, Volume = line.VolumeM3,
        })];
    }

    /// <summary>Las mismas líneas para un tramo (<c>plan[].cargas[]</c>).</summary>
    public static IReadOnlyList<Ort06LegCargo> ForLeg(HomologatedOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return [.. order.Lines.Select(line => new Ort06LegCargo { Name = Name(line), Quantity = line.Quantity, Weight = line.WeightKg, Volume = line.VolumeM3 })];
    }

    private static string Name(CargoLine line) => $"{ContainerNamePrefix} {line.IsoType}";

    private static bool FitsReference(string? booking) => booking is { Length: > 0 and <= DocumentReferenceMax };
}
