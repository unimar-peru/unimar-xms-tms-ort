using System.Text.RegularExpressions;
using Serilog;

namespace Unimar.Xms.Presentation.Observability;

/// <summary>
/// Logger de arranque (ADR-0193, S-34): existe desde la primera línea de <c>Program</c>, antes de que haya configuración,
/// y pasa por el mismo saneador de PII que el logger definitivo. Un error de arranque suele llevar una cadena de conexión o
/// una credencial en su mensaje, y la excepción en sí no se puede enmascarar con un enriquecedor (es inmutable en el
/// evento): por eso <see cref="ReportFailure"/> registra tipo y mensaje como propiedades ya enmascaradas, no la excepción.
/// </summary>
public static partial class StartupLogging
{
    /// <summary>Texto con el que se sustituye un secreto del mensaje.</summary>
    public const string Redacted = PiiSanitizerEnricher.Redacted;

    /// <summary>Configuración base del logger de arranque; quien la usa añade el sink y la crea.</summary>
    public static LoggerConfiguration Configure() => new LoggerConfiguration().Enrich.With<PiiSanitizerEnricher>();

    /// <summary>
    /// Registra un fallo de arranque sin filtrar secretos —ni el mensaje de la excepción ni el de sus internas, en claro— y
    /// devuelve la excepción que debe relanzarse en su lugar: mismo tipo base (<see cref="InvalidOperationException"/>),
    /// mensaje ya enmascarado y sin la excepción original como interna.
    /// </summary>
    public static StartupFailureException ReportFailure(Serilog.ILogger logger, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(exception);

        var type = exception.GetType().FullName;
        var message = MaskSecrets(Describe(exception));
        logger.Fatal("El arranque de XMS falló: {ErrorType}: {ErrorMessage}", type, message);
        return new StartupFailureException($"{type}: {message}");
    }

    /// <summary>
    /// Enmascara el valor de un par <c>clave=valor</c> de nombre secreto (cadenas de conexión, <c>sasl.password</c>, tokens) y
    /// las credenciales embebidas en una URL (<c>esquema://usuario:clave@host</c>).
    /// </summary>
    public static string MaskSecrets(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return UrlCredentials().Replace(SecretPair().Replace(text, "$1=" + Redacted), "://" + Redacted + "@");
    }

    private static string Describe(Exception exception) =>
        string.Join(" -> ", Chain(exception).Select(e => e.Message));

    private static IEnumerable<Exception> Chain(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
        }
    }

    // Una cadena de conexión puede traer el secreto con muchos nombres; el valor llega hasta el siguiente «;» o el fin de línea.
    [GeneratedRegex(
        @"\b(password|pwd|user\s*id|uid|secret|token|accountkey|sharedaccesskey|sharedaccesssignature|api[-_ ]?key|client[-_ ]?secret|private[-_ ]?key)\s*=\s*[^;\r\n]*",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking,
        matchTimeoutMilliseconds: 2000)]
    private static partial Regex SecretPair();

    [GeneratedRegex(@"://[^/\s:@]+:[^@\s/]+@", RegexOptions.NonBacktracking, matchTimeoutMilliseconds: 2000)]
    private static partial Regex UrlCredentials();
}

/// <summary>
/// Fallo de arranque con el mensaje ya enmascarado (<see cref="StartupLogging.ReportFailure"/>). Hereda de
/// <see cref="InvalidOperationException"/>, que es lo que ya esperaban quienes arrancan el host; no lleva la excepción
/// original como interna porque su mensaje podría traer la cadena de conexión.
/// </summary>
public sealed class StartupFailureException(string maskedMessage) : InvalidOperationException(maskedMessage);
