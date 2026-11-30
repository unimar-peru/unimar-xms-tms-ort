using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Translation;

/// <summary>
/// «Datos adicionales» (R-10, B-01): <c>dato01</c> a <c>dato20</c> sin etiqueta en el mensaje. Las posiciones son <b>propuesta</b>
/// y dependen de que LogAware asigne cada etiqueta en el TMS y la devuelva en ORT-03. Valores normalizados (Sí/No, mayúsculas).
/// </summary>
public static class AdditionalDataMapper
{
    /// <summary>Los datos adicionales de la orden; <c>null</c> si no hay ninguno.</summary>
    public static IReadOnlyDictionary<string, string>? Map(HomologatedOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        MapMaritime(values, order);
        MapReefer(values, order);
        Put(values, 17, order.WeightEstimated ? "Sí" : null);
        return values.Count == 0 ? null : values;
    }

    private static void MapMaritime(SortedDictionary<string, string> values, HomologatedOrder order)
    {
        var maritime = order.Maritime;
        Put(values, 1, TextNormalizer.Upper(maritime?.ShippingLine));
        Put(values, 2, TextNormalizer.Upper(maritime?.Vessel));
        Put(values, 3, TextNormalizer.Upper(maritime?.Voyage));
        Put(values, 4, Minutes(maritime?.Etd));
        Put(values, 5, Minutes(order.CutOff));
        Put(values, 6, TextNormalizer.Upper(maritime?.PortOfLoading));
        Put(values, 7, TextNormalizer.Upper(maritime?.PortOfDischarge));
        Put(values, 8, TextNormalizer.Clean(maritime?.DepotAppointmentNumber));
        Put(values, 9, TextNormalizer.Clean(maritime?.PortAppointmentNumber));
    }

    private static string? Minutes(DateTimeOffset? instant) => instant is { } value ? LimaTime.Minutes(value) : null;

    private static void MapReefer(SortedDictionary<string, string> values, HomologatedOrder order)
    {
        var reefer = order.Reefer;
        Put(values, 10, TextNormalizer.Clean(reefer?.Temperature));
        Put(values, 11, TextNormalizer.Clean(reefer?.Ventilation));
        Put(values, 12, YesNo(reefer?.ColdTreatment));
        Put(values, 13, YesNo(reefer?.Senasa));
        Put(values, 14, YesNo(reefer?.Fumigation));
        Put(values, 15, YesNo(reefer?.Gasification));
        Put(values, 16, YesNo(reefer?.TemperatureLetter));
    }

    private static string? YesNo(bool? flag)
    {
        if (flag is null)
        {
            return null;
        }

        return flag.Value ? "Sí" : "No";
    }

    private static void Put(SortedDictionary<string, string> values, int position, string? value)
    {
        if (value is not null)
        {
            values[$"dato{position:00}"] = value;
        }
    }
}
