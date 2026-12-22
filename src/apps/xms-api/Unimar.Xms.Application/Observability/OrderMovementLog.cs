using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Unimar.Xms.Application.Observability;

/// <summary>
/// Un movimiento de negocio de una orden para el log (CA-XMS-022, ADR-0096 §2.6), con la forma de SIL: qué pasó (<see cref="Kind"/>), los
/// códigos que se buscan en Grafana separados por espacio y el principal primero (<see cref="Codes"/>), y un dato corto (<see cref="Detail"/>,
/// «-» si no hay). Los códigos pasan por <see cref="Token"/>; un texto del tercero, por <see cref="MovementText.Redact"/>.
/// </summary>
/// <param name="Kind">Qué pasó: «Orden aceptada por LOGAWARE».</param>
/// <param name="Codes">Códigos de la orden, separados por espacio.</param>
/// <param name="Detail">Dato corto, ya saneado.</param>
public sealed record OrderMovement(string Kind, string Codes, string Detail)
{
    /// <summary>Lo que se escribe cuando no hay dato.</summary>
    public const string None = "-";

    private const int MaxTokenLength = 100;

    /// <summary>El movimiento con sus códigos; uno que no es un código (nulo, con espacios o de control) no se escribe.</summary>
    public static OrderMovement Of(string kind, IEnumerable<string?> codes, string? detail = null) =>
        new(kind, string.Join(' ', codes.Select(Token).OfType<string>().Distinct(StringComparer.Ordinal)) is { Length: > 0 } joined ? joined : None, detail ?? None);

    /// <summary>
    /// <paramref name="text"/> si es un código: letras, cifras y <c>. _ / &amp; + -</c>, hasta 100 caracteres; si no, <c>null</c>. Sin espacios,
    /// saltos de línea ni arrobas, no puede partir la línea ni llevar un texto libre o un correo (la misma regla que SIL).
    /// </summary>
    public static string? Token(string? text) =>
        text is { Length: > 0 and <= MaxTokenLength } && text.All(c => char.IsLetterOrDigit(c) || "._/&+-".Contains(c, StringComparison.Ordinal))
            ? text
            : null;
}

/// <summary>
/// Saneado del texto libre que entra al log (decisión del propietario, 2026-12-18: el motivo del tercero sí, saneado): en una sola línea
/// y sin caracteres de control ni de formato, los correos como <c>***@***</c>, las series de 8 o más dígitos como <c>***</c> aunque
/// lleven espacios, puntos, guiones, barras, paréntesis, <c>+</c> o rayas tipográficas entre grupos (documentos y teléfonos: <c>987 654 321</c>,
/// <c>+51 987 654 321</c>, <c>(01) 234-5678</c>, <c>4567890-1</c>), salvo las fechas <c>aaaa-mm-dd</c> y <c>dd/mm/aaaa</c>, que se
/// conservan; hasta 5 textos separados por <c> | </c> y 300 caracteres en total. Un nombre de persona no se puede detectar: por eso el
/// rechazo de XMS no lleva texto.
/// </summary>
public static partial class MovementText
{
    /// <summary>Largo máximo del detalle.</summary>
    public const int MaxLength = 300;

    /// <summary>Máximo de textos que se juntan.</summary>
    public const int MaxTexts = 5;

    /// <summary>
    /// Lo que se lee de cada texto, ANTES de las expresiones: la entrada es del tercero y el coste no depende de su largo. Los blancos se
    /// colapsan después, así que una serie tras muchos espacios se sigue enmascarando entera.
    /// </summary>
    public const int MaxInputLength = 2_000;

    private const int MinSeriesDigits = 8;
    private const string Masked = "***";

    // Separadores entre grupos de una serie: espacio, punto, guion, barra, paréntesis, «+» y las rayas tipográficas U+2010, U+2013 y U+2212.
    private const string SeriesSeparators = " .-/()+\u2010\u2013\u2212";

    /// <summary>Los textos saneados en una línea, o «-» si no queda ninguno.</summary>
    public static string Redact(IEnumerable<string?> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var line = string.Join(" | ", texts.Select(Clean).Where(text => text.Length > 0).Take(MaxTexts));
        if (line.Length == 0)
        {
            return OrderMovement.None;
        }

        return line.Length <= MaxLength ? line : line[..MaxLength];
    }

    private static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        return MaskOrHide(OneLine(Bounded(text)), MaskAll);
    }

    /// <summary>
    /// <paramref name="mask"/> aplicado a <paramref name="line"/>; si una expresión vence su plazo, el texto entero tapado (<c>***</c>).
    /// D-030: un plazo vencido no rompe el flujo (la línea se escribe después de confirmar) y, en un saneador, «sin coincidencia» sería
    /// dejar pasar el original.
    /// </summary>
    internal static string MaskOrHide(string line, Func<string, string> mask)
    {
        try
        {
            return mask(line);
        }
        catch (RegexMatchTimeoutException)
        {
            return Masked;
        }
    }

    private static string MaskAll(string line) => Series().Replace(Email().Replace(line, "***@***"), MaskSeries);

    // Un corte puede partir una serie o un correo: se descartan la última palabra y la cola de cifras y separadores que queda antes.
    private static ReadOnlySpan<char> Bounded(string text)
    {
        if (text.Length <= MaxInputLength)
        {
            return text;
        }

        var kept = text.AsSpan(0, MaxInputLength);
        var end = kept.Length;
        while (end > 0 && !char.IsWhiteSpace(kept[end - 1]))
        {
            end--;
        }

        while (end > 0 && IsSeriesTail(kept[end - 1]))
        {
            end--;
        }

        return kept[..end];
    }

    private static bool IsSeriesTail(char c) => char.IsWhiteSpace(c) || char.IsDigit(c) || IsInvisible(c) || SeriesSeparators.Contains(c, StringComparison.Ordinal);

    // Una línea: cada tramo de blancos (saltos, tabuladores, U+2028, U+0085) es un espacio; los controles y los caracteres de formato
    // (\0, ESC, ancho cero, marcas de dirección) se quitan, para que no partan la línea ni separen las cifras de una serie.
    private static string OneLine(ReadOnlySpan<char> text)
    {
        var line = new System.Text.StringBuilder(text.Length);
        var space = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                space = line.Length > 0;
            }
            else if (!IsInvisible(c))
            {
                if (space)
                {
                    line.Append(' ');
                    space = false;
                }

                line.Append(c);
            }
        }

        return line.ToString();
    }

    private static bool IsInvisible(char c) => char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format;

    private static string MaskSeries(Match match) =>
        match.Groups["date"].Success || match.Value.Count(char.IsDigit) < MinSeriesDigits ? match.Value : Masked;

    // D-030: motor lineal y plazo de 2 s solo como red de seguridad (con 100 ms vencía en falso con la CPU escasa).
    [GeneratedRegex(@"[^\s@|]+@[^\s@|]+", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, matchTimeoutMilliseconds: 2_000)]
    private static partial Regex Email();

    // Una fecha (que se conserva) o una serie: grupos de cifras con hasta 3 separadores entre ellos, que no empieza tras una cifra ni
    // absorbe una fecha. Los grupos y los separadores no comparten caracteres: no hay retroceso que crezca con la entrada. Usa lookaround,
    // así que no puede ir con NonBacktracking: queda el plazo de 2 s de D-030 como red y MaskOrHide si vence.
    [GeneratedRegex(
        @"(?<date>(?<!\d)(?:\d{4}-\d{2}-\d{2}|\d{2}/\d{2}/\d{4})(?!\d))|(?<!\d)[+(]?\d+(?:[ .\-/()+\u2010\u2013\u2212]{1,3}(?!(?:\d{4}-\d{2}-\d{2}|\d{2}/\d{2}/\d{4})(?!\d))\d+)*",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 2_000)]
    private static partial Regex Series();
}

/// <summary>
/// La línea de negocio de cada movimiento de una orden, la misma plantilla que SIL: <c>Movimiento · tipo · códigos · detalle</c>, en
/// Information. Los códigos van en el TEXTO (la búsqueda del tablero es <c>|= "código"</c>) y también como propiedades para filtrar.
/// Quien escribe lo hace después de confirmar su transacción: un intento que se deshace no deja línea.
/// </summary>
public static partial class OrderMovementLog
{
    /// <summary>Escribe <paramref name="movement"/> en <paramref name="logger"/>.</summary>
    public static void Write(ILogger logger, OrderMovement movement)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(movement);
        Moved(logger, movement.Kind, movement.Codes, movement.Detail);
    }

    // Una propiedad estructurada por argumento: la plantilla impone la firma.
#pragma warning disable S107
    [LoggerMessage(Level = LogLevel.Information, Message = "Movimiento · {MovementKind:l} · {MovementCodes:l} · {MovementDetail:l}")]
    private static partial void Moved(ILogger logger, string movementKind, string movementCodes, string movementDetail);
#pragma warning restore S107
}
