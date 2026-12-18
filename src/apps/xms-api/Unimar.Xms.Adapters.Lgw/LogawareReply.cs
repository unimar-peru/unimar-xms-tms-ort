using System.Text.Json;
using System.Text.RegularExpressions;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>Cómo se trata lo que respondió LOGAWARE.</summary>
public enum ReplyKind
{
    /// <summary>La operación se hizo.</summary>
    Success = 0,

    /// <summary>LOGAWARE rechazó por una regla de negocio: se publica el rechazo y no se reintenta.</summary>
    Business = 1,

    /// <summary>La sesión no es válida: hay que volver a autenticarse (una sola vez).</summary>
    Authentication = 2,

    /// <summary>Falla técnica de LOGAWARE: indisponibilidad, límite o ruta errónea.</summary>
    Transient = 3,

    /// <summary>No se sabe: «ante la duda, falla técnica» y se reintenta en sitio.</summary>
    Unclassified = 4,
}

/// <summary>Una regla del catálogo de errores por texto: si el mensaje coincide con <see cref="Pattern"/>, se trata como <see cref="Kind"/>.</summary>
/// <param name="Pattern">Expresión regular (sin distinguir mayúsculas).</param>
/// <param name="Kind">Tratamiento.</param>
/// <param name="Code">Código estable del motivo.</param>
public sealed record ErrorRule(string Pattern, ReplyKind Kind, string Code);

/// <summary>
/// <b>Punto de ajuste explícito</b> de la clasificación de errores por texto (B-08): LOGAWARE responde textos en <c>errors</c>
/// (una lista de cadenas, según el Swagger) y no entrega catálogo de códigos. Las reglas son <b>propuesta</b> (los textos reales de
/// error siguen siendo una pregunta abierta a LOGAWARE), van de la más específica a la más general y se ajustan aquí cuando la
/// operación real las corrija, sin tocar el resto del adaptador.
/// </summary>
public sealed class LogawareErrorCatalog
{
    /// <summary>Largo máximo del mensaje que se contrasta con las reglas: lo que pasa de ahí no decide la clasificación.</summary>
    public const int MaxMatchedLength = 1000;

    // Motor lineal (NonBacktracking): el costo es proporcional al largo del mensaje y no hay retroceso que explotar (ReDoS).
    // El plazo es solo una red de seguridad amplia: uno corto (100 ms) vencía en falso cuando el proceso estaba sin CPU.
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    private readonly List<(Regex Pattern, ErrorRule Rule)> _rules;

    /// <summary>Crea el catálogo con las reglas dadas, en orden de prioridad.</summary>
    public LogawareErrorCatalog(IEnumerable<ErrorRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules = [.. rules.Select(rule => (new Regex(rule.Pattern, Options, MatchTimeout), rule))];
    }

    /// <summary>Reglas comunes a toda API de LOGAWARE (propuesta).</summary>
    public static IReadOnlyList<ErrorRule> CommonRules { get; } =
    [
        new(@"(token|sesi[oó]n|autentic).*(inv[aá]lid|venc|expir|caduc|requerid)|no autorizad|unauthorized", ReplyKind.Authentication, "lgw.auth.expired"),
        new(@"timeout|tiempo de espera|temporalmente|no disponible|intente (de nuevo|m[aá]s tarde)", ReplyKind.Transient, "lgw.unavailable"),
    ];

    /// <summary>Catálogo con las reglas comunes y las propias de un adaptador, que tienen prioridad.</summary>
    public static LogawareErrorCatalog With(IEnumerable<ErrorRule> specific)
    {
        ArgumentNullException.ThrowIfNull(specific);
        return new LogawareErrorCatalog([.. specific, .. CommonRules]);
    }

    /// <summary>La primera regla que coincide con algún mensaje, o <c>null</c> si ninguna.</summary>
    public ErrorRule? Match(IReadOnlyList<string> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        foreach (var (pattern, rule) in _rules)
        {
            if (messages.Any(message => IsMatch(pattern, message)))
            {
                return rule;
            }
        }

        return null;
    }

    // Ante un plazo vencido no hay coincidencia: la respuesta cae en «ante la duda, falla técnica» en vez de romper el flujo.
    private static bool IsMatch(Regex pattern, string message)
    {
        var text = message.Length <= MaxMatchedLength ? message : message[..MaxMatchedLength];
        try
        {
            return pattern.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}

/// <summary>Lo que LOGAWARE respondió, ya interpretado: tratamiento, código del motivo, mensajes y cuerpo.</summary>
/// <param name="Kind">Tratamiento.</param>
/// <param name="Status">Código HTTP.</param>
/// <param name="Code">Código estable del motivo; vacío si fue éxito.</param>
/// <param name="Messages">Mensajes de <c>errors</c> de LOGAWARE, sin cuerpos completos.</param>
/// <param name="Body">Cuerpo JSON de la respuesta, si lo hay (el sobre <c>{"errors", "data", "isSuccess"}</c>).</param>
public sealed record LogawareReply(ReplyKind Kind, int Status, string Code, IReadOnlyList<string> Messages, JsonElement? Body)
{
    /// <summary>Largo máximo del motivo que viaja a SIL.</summary>
    public const int MaxReasonLength = 480;

    /// <summary>Los mensajes en un solo texto acotado, apto para el motivo de un rechazo.</summary>
    public string Reason
    {
        get
        {
            var text = Messages.Count == 0 ? $"LOGAWARE respondió HTTP {Status}." : string.Join("; ", Messages);
            return text.Length <= MaxReasonLength ? text : text[..MaxReasonLength];
        }
    }
}
