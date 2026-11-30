using Confluent.Kafka;
using Unimar.Xms.Domain.Common;
using DomainError = Unimar.Xms.Domain.Common.Error;

namespace Unimar.Xms.Tools.DlqReplay.Kafka;

/// <summary>
/// Conexión a Kafka, SOLO por entorno (S-43): las mismas variables que usa la API (<c>Messaging__Kafka__*</c>), para que quien opera
/// no mantenga una segunda configuración. Ningún valor se acepta por argumento ni se imprime (la clave del certificado menos aún).
/// </summary>
public sealed record KafkaSettings(
    string BootstrapServers,
    SecurityProtocol Protocol,
    string? CaLocation,
    string? CertificateLocation,
    string? KeyLocation,
    string? KeyPassword)
{
    /// <summary>Variable con los servidores de arranque.</summary>
    public const string BootstrapVariable = "Messaging__Kafka__BootstrapServers";

    /// <summary>Variable con el protocolo de seguridad (<c>Ssl</c> por omisión; <c>Plaintext</c> exige <see cref="AllowPlaintextVariable"/>).</summary>
    public const string ProtocolVariable = "Messaging__Kafka__SecurityProtocol";

    /// <summary>Variable que autoriza el protocolo sin cifrar (solo entornos locales).</summary>
    public const string AllowPlaintextVariable = "Messaging__Kafka__AllowPlaintext";

    /// <summary>Error de configuración ausente o inválida.</summary>
    public static readonly DomainError Missing = new("dlqreplay.kafka.missing", $"Define {BootstrapVariable} en el entorno.");

    /// <summary>Error de protocolo sin cifrar no autorizado.</summary>
    public static readonly DomainError PlaintextNotAllowed = new("dlqreplay.kafka.plaintext", $"El protocolo sin cifrar exige {AllowPlaintextVariable}=true (solo para entornos locales).");

    /// <summary>Error de protocolo desconocido.</summary>
    public static readonly DomainError UnknownProtocol = new("dlqreplay.kafka.protocol", $"{ProtocolVariable} debe ser Ssl o Plaintext.");

    /// <summary>Lee la conexión del entorno.</summary>
    public static Result<KafkaSettings> FromEnvironment(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var bootstrap = environment(BootstrapVariable);
        if (string.IsNullOrWhiteSpace(bootstrap))
        {
            return Result<KafkaSettings>.Failure(Missing);
        }

        var protocol = ParseProtocol(environment(ProtocolVariable));
        if (protocol is null)
        {
            return Result<KafkaSettings>.Failure(UnknownProtocol);
        }

        if (protocol == SecurityProtocol.Plaintext && !string.Equals(environment(AllowPlaintextVariable), "true", StringComparison.OrdinalIgnoreCase))
        {
            return Result<KafkaSettings>.Failure(PlaintextNotAllowed);
        }

        return Result<KafkaSettings>.Success(new KafkaSettings(
            bootstrap.Trim(),
            protocol.Value,
            Value(environment, "Messaging__Kafka__SslCaLocation"),
            Value(environment, "Messaging__Kafka__SslCertificateLocation"),
            Value(environment, "Messaging__Kafka__SslKeyLocation"),
            Value(environment, "Messaging__Kafka__SslKeyPassword")));
    }

    /// <summary>Aplica la conexión a la configuración de un cliente de Kafka.</summary>
    public void Apply(ClientConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.BootstrapServers = BootstrapServers;
        config.SecurityProtocol = Protocol;
        config.SslCaLocation = CaLocation;
        config.SslCertificateLocation = CertificateLocation;
        config.SslKeyLocation = KeyLocation;
        config.SslKeyPassword = KeyPassword;
    }

    private static SecurityProtocol? ParseProtocol(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        null or "" or "SSL" => SecurityProtocol.Ssl,
        "PLAINTEXT" => SecurityProtocol.Plaintext,
        _ => null,
    };

    private static string? Value(Func<string, string?> environment, string name) =>
        environment(name) is { } value && !string.IsNullOrWhiteSpace(value) ? value : null;
}
