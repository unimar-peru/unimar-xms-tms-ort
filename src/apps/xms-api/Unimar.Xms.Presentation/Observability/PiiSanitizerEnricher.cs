using System.Text.RegularExpressions;
using Serilog.Core;
using Serilog.Events;

namespace Unimar.Xms.Presentation.Observability;

/// <summary>
/// ADR-0065: enmascara el PII y las credenciales de cada evento antes de que lo vea ningún sink. Reemplaza por
/// <c>[REDACTED]</c> las propiedades de nombre sensible (insensible a mayúsculas) y enmascara cualquier cadena con forma
/// de correo, también dentro de estructuras destructuradas. Los tokens de los terceros (LOGAWARE) y los secretos nunca
/// deben llegar a un registro.
/// </summary>
public sealed partial class PiiSanitizerEnricher : ILogEventEnricher
{
    /// <summary>Texto con el que se sustituye un valor sensible.</summary>
    public const string Redacted = "[REDACTED]";

    private static readonly HashSet<string> SensitiveNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "email", "emailaddress", "mail", "password", "passwordhash", "passwordtext", "token", "accesstoken",
        "refreshtoken", "bearertoken", "idtoken", "secret", "apikey", "apisecret", "clientsecret", "ssn",
        "nationalid", "taxid", "identityreference", "authorization",
        "querystring", "phone", "phonenumber",
    };

    [GeneratedRegex(@"[^\s@]+@[^\s@]+\.[^\s@]+", RegexOptions.NonBacktracking, matchTimeoutMilliseconds: 2000)]
    private static partial Regex EmailShape();

    /// <inheritdoc />
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        ArgumentNullException.ThrowIfNull(propertyFactory);

        foreach (var property in logEvent.Properties.ToList())
        {
            var cleaned = Clean(property.Key, property.Value);
            if (!ReferenceEquals(cleaned, property.Value))
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(property.Key, cleaned));
            }
        }
    }

    private static LogEventPropertyValue Clean(string name, LogEventPropertyValue value) => value switch
    {
        _ when SensitiveNames.Contains(name) && value is not StructureValue => new ScalarValue(Redacted),
        ScalarValue { Value: string text } when EmailShape().IsMatch(text) => new ScalarValue(EmailShape().Replace(text, "***@***")),
        StructureValue structure => CleanStructure(structure),
        SequenceValue sequence => new SequenceValue(sequence.Elements.Select(e => Clean(string.Empty, e))),
        _ => value,
    };

    private static StructureValue CleanStructure(StructureValue structure) => new(
        structure.Properties.Select(p => new LogEventProperty(p.Name, Clean(p.Name, p.Value))),
        structure.TypeTag);
}
