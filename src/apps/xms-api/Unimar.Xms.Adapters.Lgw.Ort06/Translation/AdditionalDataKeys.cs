namespace Unimar.Xms.Adapters.Lgw.Ort06.Translation;

/// <summary>
/// Qué dato va en cada posición de «Datos adicionales» (<c>datosAdicionales</c>, R-10): el mensaje no lleva etiquetas, así que el
/// significado lo da el registro del TMS. El área usuaria registró <c>dato01</c> a <c>dato17</c> en este orden; <c>dato18</c> y
/// <c>dato19</c> son <b>propuesta</b> y no se envían.
/// </summary>
public static class AdditionalDataKeys
{
    /// <summary>Código de la aduana del puerto de embarque (<see cref="Ort06Options.CustomsOffices"/>).</summary>
    public const string CustomsOffice = "dato01";

    /// <summary>Código del régimen aduanero del tipo de operación (<see cref="Ort06Options.CustomsRegimes"/>).</summary>
    public const string CustomsRegime = "dato02";

    /// <summary>Viaje.</summary>
    public const string Voyage = "dato03";

    /// <summary>Zarpe, en hora de Lima.</summary>
    public const string Etd = "dato04";

    /// <summary>Cut-off de carga, en hora de Lima.</summary>
    public const string CutOff = "dato05";

    /// <summary>Puerto de embarque.</summary>
    public const string PortOfLoading = "dato06";

    /// <summary>Puerto de descarga.</summary>
    public const string PortOfDischarge = "dato07";

    /// <summary>Naviera.</summary>
    public const string ShippingLine = "dato08";

    /// <summary>Nave.</summary>
    public const string Vessel = "dato09";

    /// <summary>Temperatura.</summary>
    public const string Temperature = "dato10";

    /// <summary>Ventilación.</summary>
    public const string Ventilation = "dato11";

    /// <summary>Cold treatment (Sí/No).</summary>
    public const string ColdTreatment = "dato12";

    /// <summary>SENASA (Sí/No).</summary>
    public const string Senasa = "dato13";

    /// <summary>Fumigación (Sí/No).</summary>
    public const string Fumigation = "dato14";

    /// <summary>Gasificación (Sí/No).</summary>
    public const string Gasification = "dato15";

    /// <summary>Carta de temperatura (Sí/No).</summary>
    public const string TemperatureLetter = "dato16";

    /// <summary>Peso estimado (Sí/No).</summary>
    public const string WeightEstimated = "dato17";

    /// <summary>N.° de cita del depósito; SIL no la envía.</summary>
    public const string DepotAppointment = "dato18";

    /// <summary>N.° de cita de puerto; SIL no la envía.</summary>
    public const string PortAppointment = "dato19";

    /// <summary>Los que se envían si la configuración no dice otra cosa: los 17 registrados en el TMS.</summary>
    public static IReadOnlyList<string> SentByDefault { get; } =
    [
        CustomsOffice, CustomsRegime, Voyage, Etd, CutOff, PortOfLoading, PortOfDischarge, ShippingLine, Vessel, Temperature, Ventilation,
        ColdTreatment, Senasa, Fumigation, Gasification, TemperatureLetter, WeightEstimated,
    ];

    /// <summary>Todas las posiciones definidas, en orden.</summary>
    public static IReadOnlyList<string> All { get; } = [.. SentByDefault, DepotAppointment, PortAppointment];
}
