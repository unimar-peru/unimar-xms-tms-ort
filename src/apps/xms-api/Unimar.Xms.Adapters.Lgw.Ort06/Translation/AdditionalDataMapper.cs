using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Translation;

/// <summary>
/// «Datos adicionales» (R-10, B-01): el valor de cada posición de <see cref="AdditionalDataKeys"/>, normalizado (Sí/No, mayúsculas, hora de
/// Lima). Viajan siempre todos los que la configuración envía (<see cref="HomologatedOrder.SentAdditionalData"/>): el que la orden no trae,
/// como texto vacío, según pidió el área usuaria.
/// </summary>
public static class AdditionalDataMapper
{
    /// <summary>Los datos adicionales de la orden; <c>null</c> si no hay ninguno que enviar.</summary>
    public static IReadOnlyDictionary<string, string>? Map(HomologatedOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in Customs(order).Concat(Maritime(order)).Concat(Reefer(order)).Where(data => order.SentAdditionalData.Contains(data.Key)))
        {
            values[key] = value ?? string.Empty;
        }

        return values.Count == 0 ? null : values;
    }

    // La aduana es un código, no un número: viaja como texto y conserva sus ceros (046). La aduana y el régimen nunca van vacíos: si faltan, la
    // validación previa ya rechazó la orden.
    private static IEnumerable<(string Key, string? Value)> Customs(HomologatedOrder order) =>
        new (string Key, string? Value)[]
        {
            (AdditionalDataKeys.CustomsOffice, order.CustomsOffice),
            (AdditionalDataKeys.CustomsRegime, order.CustomsRegime),
        }.Where(data => data.Value is not null);

    private static IEnumerable<(string Key, string? Value)> Maritime(HomologatedOrder order)
    {
        var maritime = order.Maritime;
        return
        [
            (AdditionalDataKeys.Voyage, TextNormalizer.Upper(maritime?.Voyage)),
            (AdditionalDataKeys.Etd, Minutes(maritime?.Etd)),
            (AdditionalDataKeys.CutOff, Minutes(order.CutOff)),
            (AdditionalDataKeys.PortOfLoading, TextNormalizer.Upper(maritime?.PortOfLoading)),
            (AdditionalDataKeys.PortOfDischarge, TextNormalizer.Upper(maritime?.PortOfDischarge)),
            (AdditionalDataKeys.ShippingLine, TextNormalizer.Upper(maritime?.ShippingLine)),
            (AdditionalDataKeys.Vessel, TextNormalizer.Upper(maritime?.Vessel)),
            (AdditionalDataKeys.DepotAppointment, TextNormalizer.Clean(maritime?.DepotAppointmentNumber)),
            (AdditionalDataKeys.PortAppointment, TextNormalizer.Clean(maritime?.PortAppointmentNumber)),
        ];
    }

    private static IEnumerable<(string Key, string? Value)> Reefer(HomologatedOrder order)
    {
        var reefer = order.Reefer;
        return
        [
            (AdditionalDataKeys.Temperature, TextNormalizer.Clean(reefer?.Temperature)),
            (AdditionalDataKeys.Ventilation, TextNormalizer.Clean(reefer?.Ventilation)),
            (AdditionalDataKeys.ColdTreatment, YesNo(reefer?.ColdTreatment)),
            (AdditionalDataKeys.Senasa, YesNo(reefer?.Senasa)),
            (AdditionalDataKeys.Fumigation, YesNo(reefer?.Fumigation)),
            (AdditionalDataKeys.Gasification, YesNo(reefer?.Gasification)),
            (AdditionalDataKeys.TemperatureLetter, YesNo(reefer?.TemperatureLetter)),
            (AdditionalDataKeys.WeightEstimated, YesNo(order.WeightEstimated)),
        ];
    }

    private static string? Minutes(DateTimeOffset? instant) => instant is { } value ? LimaTime.Minutes(value) : null;

    private static string? YesNo(bool? flag) => flag switch
    {
        null => null,
        true => "Sí",
        false => "No",
    };
}
