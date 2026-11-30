using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Translation;

/// <summary>
/// Arma la cabecera de ORT-06 con lo <b>común</b> a toda plantilla: identidad, referencias, catálogos, carga, presupuesto y campos
/// nuevos de la v0.2 (D-052). Los recojos, las entregas y el plan los aporta la plantilla de tramos (<see cref="RouteLayout"/>).
/// <c>paquetes[]</c> no se envía (G-024); lo «No soportado» sin valor por defecto en el seguimiento se omite.
/// </summary>
public static class Ort06HeaderMapper
{
    /// <summary>La cabecera de alta o reenvío de la orden con los tramos de la plantilla.</summary>
    public static Ort06Header Map(HomologatedOrder order, RouteLayout layout)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(layout);
        return Identity(order) with
        {
            AirConditioning = order.Refrigerated ? true : null,
            Temperature = order.Temperature,
            Modality = order.Modality,
            Value = order.CargoValue,
            CategoryCode = order.CargoCategory.Code,
            CategoryName = order.CargoCategory.Name,
            CargoTypeCode = order.CargoType.Code,
            CargoTypeName = order.CargoType.Name,
            ServiceTypeName = order.ServiceTypeName,
            Priority = order.Priority,
            CostCenterCode = order.CostCenterCode,
            ContactName = order.Contact?.Name,
            ContactMail = order.Contact?.Mail,
            ContactMobile = order.Contact?.Mobile,
            PointToPoint = false,
            DeliveryInOneTrip = order.DeliveryInOneTrip,
            RequestedStart = LimaTime.Seconds(order.Windows.DepotPickup.Start),
            RequestedEnd = LimaTime.Seconds(order.Windows.PortEntry.End),
            Notes = order.Notes,
            Budget = order.Budget is { IsEmpty: false } budget ? budget : null,
            Cargo = CargoLines.ForHeader(order),
            Pickups = layout.Pickups,
            Deliveries = layout.Deliveries,
            Plan = layout.Plan,
            AdditionalData = AdditionalDataMapper.Map(order),
        };
    }

    private static Ort06Header Identity(HomologatedOrder order) => new()
    {
        CustomerDocument = order.CustomerRuc,
        CarrierDocument = order.CarrierDocument,
        ReferenceA = order.Expedient,
        ReferenceB = order.Booking,
        ErpCodigo = order.ErpCodigo,
    };
}
