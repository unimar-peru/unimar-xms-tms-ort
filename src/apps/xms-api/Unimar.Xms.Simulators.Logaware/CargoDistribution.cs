using System.Text.Json;

namespace Unimar.Xms.Simulators.Logaware;

/// <summary>
/// La regla de negocio de LOGAWARE que el Swagger no declara: por cada carga, emparejada por nombre, la suma de cantidad, peso y volumen
/// repartida en <c>planes[].cargas[]</c> es la de <c>cargas[]</c>. Comprobada contra UNITST el 2026-12-22, donde una orden con la misma
/// carga completa en dos tramos se rechazó con <see cref="Mismatch"/>. Sin <c>planes</c> no hay reparto que comprobar. SUPUESTO: el texto
/// es el mismo si lo que no cuadra es el peso o el volumen, o si el nombre solo está en un lado.
/// </summary>
public static class CargoDistribution
{
    /// <summary>El texto con que LOGAWARE rechaza la orden, con el nombre de la carga que no cuadra.</summary>
    public static string Mismatch(string cargoName) => $"La cantidad distribuida de “{cargoName}” no coincide de la cantidad total de la carga.";

    /// <summary>Un error por cada carga que no cuadra. La orden ya cumple el esquema (<see cref="OrtContract"/>).</summary>
    public static IReadOnlyList<string> Check(JsonElement order)
    {
        var legs = Items(order, "planes").ToList();
        if (legs.Count == 0)
        {
            return [];
        }

        var declared = Totals(Items(order, "cargas"));
        var distributed = Totals(legs.SelectMany(leg => Items(leg, "cargas")));
        return
        [
            .. declared.Keys.Union(distributed.Keys, StringComparer.Ordinal)
                .Where(name => declared.GetValueOrDefault(name) != distributed.GetValueOrDefault(name))
                .Select(Mismatch),
        ];
    }

    private static Dictionary<string, Total> Totals(IEnumerable<JsonElement> cargo) =>
        cargo.GroupBy(line => line.GetProperty("nombre").GetString()!, StringComparer.Ordinal).ToDictionary(
            same => same.Key,
            same => new Total(Sum(same, "cantidad"), Sum(same, "peso"), Sum(same, "volumen")),
            StringComparer.Ordinal);

    // En decimal: con double, 67.7 + 67.7 + 67.7 no es 203.1.
    private static decimal Sum(IEnumerable<JsonElement> cargo, string field) => cargo.Sum(line => line.GetProperty(field).GetDecimal());

    private static IEnumerable<JsonElement> Items(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];

    private readonly record struct Total(decimal Quantity, decimal Weight, decimal Volume);
}
