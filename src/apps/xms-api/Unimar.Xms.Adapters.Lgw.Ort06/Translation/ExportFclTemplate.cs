using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Application.Homologation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Translation;

/// <summary>Lo que una plantilla de tramos aporta a la cabecera: recojos, entregas y plan, con la carga de cada tramo.</summary>
/// <param name="Pickups">Recojos.</param>
/// <param name="Deliveries">Entregas.</param>
/// <param name="Plan">Tramos.</param>
public sealed record RouteLayout(
    IReadOnlyList<Ort06Pickup> Pickups,
    IReadOnlyList<Ort06Delivery> Deliveries,
    IReadOnlyList<Ort06Leg> Plan);

/// <summary>
/// Plantilla de tramos por tipo de operación (R-03, patrón Strategy): cada tipo de operación aporta la suya y la elige la Factory
/// con las reglas de <see cref="Ort06RouteRules"/> (D-052); no hay <c>switch</c> por tipo. Una plantilla nueva exige su regla allí y su
/// registro en el módulo (una prueba de convención lo comprueba).
/// </summary>
public interface IRouteTemplate
{
    /// <summary>Arma los tramos de la orden.</summary>
    RouteLayout Build(HomologatedOrder order);
}

/// <summary>
/// Embarque de contenedores en exportación (R-03). XMS arma <b>siempre</b> dos tramos; SIL no define planes (D-052). Tramo 1: recojo
/// en el depósito temporal y entrega en el lugar de llenado. Tramo 2: recojo en el lugar de llenado y entrega en el puerto de
/// embarque con su institución portuaria. <c>localRecojos[]</c>, <c>lugarEntregas[]</c> y <c>planes[]</c> siguen esa
/// secuencia. El tramo 1 lleva los contenedores vacíos y el tramo 2 los llenos (<see cref="CargoLines"/>).
/// </summary>
public sealed class ExportFclTemplate : IRouteTemplate
{
    /// <summary>Coordenada que se envía: el seguimiento marca latitud y longitud «No soportado» y fija 0.0 (F-057, F-058, F-068, F-069).</summary>
    public const string UnknownCoordinate = "0.0";

    /// <inheritdoc />
    public RouteLayout Build(HomologatedOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var places = order.Places;
        var windows = order.Windows;
        var depot = new Stop(places.TemporaryDepot, windows.DepotPickup);
        var filling = new Stop(places.FillingPlace, windows.Filling);
        var port = new Stop(places.Port, windows.PortEntry);
        return new RouteLayout(
            [Pickup(depot), Pickup(filling)],
            [Delivery(filling), Delivery(port)],
            [Leg(depot, filling, CargoLines.Empty(order)), Leg(filling, port, CargoLines.Full(order))]);
    }

    private static Ort06Pickup Pickup(Stop stop) => new()
    {
        Name = stop.Place.Name, Address = stop.Place.Address, Ubigeo = stop.Place.Ubigeo,
        Latitude = UnknownCoordinate, Longitude = UnknownCoordinate,
        WindowStart = LimaTime.Minutes(stop.Window.Start), WindowEnd = LimaTime.Minutes(stop.Window.End),
    };

    private static Ort06Delivery Delivery(Stop stop) => new()
    {
        Name = stop.Place.Name, Address = stop.Place.Address, Ubigeo = stop.Place.Ubigeo,
        Latitude = UnknownCoordinate, Longitude = UnknownCoordinate,
        WindowStart = LimaTime.Minutes(stop.Window.Start), WindowEnd = LimaTime.Minutes(stop.Window.End),
    };

    private static Ort06Leg Leg(Stop from, Stop to, IReadOnlyList<Ort06LegCargo> cargo) => new()
    {
        PickupName = from.Place.Name,
        PickupStart = LimaTime.Minutes(from.Window.Start),
        PickupEnd = LimaTime.Minutes(from.Window.End),
        DeliveryName = to.Place.Name,
        DeliveryStart = LimaTime.Seconds(to.Window.Start),
        DeliveryEnd = LimaTime.Seconds(to.Window.End),
        Cargo = cargo,
    };

    private sealed record Stop(LocationDetail Place, TimeWindow Window);
}
