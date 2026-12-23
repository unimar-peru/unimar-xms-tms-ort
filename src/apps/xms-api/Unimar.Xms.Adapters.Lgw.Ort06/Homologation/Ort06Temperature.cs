using System.Globalization;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

/// <summary>
/// La temperatura de la carga refrigerada como número (<c>temperatura</c>, NUMERIC 8,2). SIL la informa como texto con signo
/// (<c>-0.5</c>); el mismo texto va a <c>dato10</c> de «Datos adicionales» si se activa. Solo aplica con carga refrigerada (F-096).
/// </summary>
public static class Ort06Temperature
{
    private const int Decimals = 2;
    private const NumberStyles Style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

    /// <summary>El valor numérico del texto, en °C con hasta dos decimales y dentro de NUMERIC(8,2); <c>false</c> si no lo es.</summary>
    public static bool TryParse(string? text, out decimal value)
    {
        value = 0m;
        if (!decimal.TryParse(text?.Trim(), Style, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        var rounded = Math.Round(parsed, Decimals, MidpointRounding.AwayFromZero);
        if (rounded != parsed || Math.Abs(rounded) > Ort06Limits.Temperature)
        {
            return false;
        }

        value = rounded;
        return true;
    }

    /// <summary>La temperatura a enviar: solo si la carga es refrigerada y el texto es un número válido.</summary>
    public static decimal? ToSend(bool refrigerated, string? text) => refrigerated && TryParse(text, out var value) ? value : null;
}
