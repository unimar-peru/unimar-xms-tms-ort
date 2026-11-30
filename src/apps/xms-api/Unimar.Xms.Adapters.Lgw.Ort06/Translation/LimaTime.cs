using System.Globalization;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Translation;

/// <summary>
/// Fechas de ORT-06: hora local de Lima (UTC-5, sin horario de verano) y sin zona en el texto, con dos formatos según el campo
/// (R-06, B-18): <c>YYYY-MM-DDTHH:MM</c> o <c>YYYY-MM-DDTHH:MM:SS</c>. SIL emite instantes; el adaptador los convierte aquí.
/// La zona del TMS es <b>propuesta</b> hasta confirmarla con LogAware (B-18).
/// </summary>
public static class LimaTime
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(-5);

    /// <summary>Formato de minutos: ventanas de recojo, de entrega y de los tramos de recojo.</summary>
    public static string Minutes(DateTimeOffset instant) => Local(instant).ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Formato de segundos: <c>fechaInicioReq</c>, <c>fechaFinReq</c> y las ventanas de entrega del plan.</summary>
    public static string Seconds(DateTimeOffset instant) => Local(instant).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    private static DateTime Local(DateTimeOffset instant) => instant.ToOffset(Offset).DateTime;
}
