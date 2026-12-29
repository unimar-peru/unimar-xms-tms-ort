using Unimar.Xms.Adapters.Lgw;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Infrastructure;

namespace Unimar.Xms.Presentation.Configuration;

/// <summary>
/// Guarda de arranque de <c>Uat</c> y <c>Production</c> (fail fast, S-43): enumera lo que falta o sobra en la configuración ya completa.
/// Pura y sin efectos: recibe la configuración y un resolvedor de secretos y devuelve problemas, nunca valores. Los secretos llegan
/// por entorno (<c>ConnectionStrings__Xms</c>, <c>Messaging__Kafka__*</c>, referencias <c>env:</c>/<c>file:</c> de LO-01); aquí solo se
/// comprueba que existan, no se leen más allá de eso ni se escriben en el mensaje.
/// </summary>
public sealed class ManagedEnvironmentGuard(IConfiguration configuration, ISecretResolver secrets)
{
    private const string KafkaSection = "Messaging:Kafka";

    /// <summary>Los problemas encontrados, cada uno con la clave afectada; vacío si el ambiente puede arrancar.</summary>
    public IReadOnlyList<string> Problems() =>
    [
        .. DatabaseProblems(),
        .. KafkaProblems(),
        .. LogawareProblems(),
    ];

    private IEnumerable<string> DatabaseProblems()
    {
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString(DependencyInjection.ConnectionStringName)))
        {
            yield return $"Falta ConnectionStrings:{DependencyInjection.ConnectionStringName} (variable de entorno ConnectionStrings__{DependencyInjection.ConnectionStringName}).";
        }
    }

    private IEnumerable<string> KafkaProblems()
    {
        if (string.IsNullOrWhiteSpace(configuration[$"{KafkaSection}:BootstrapServers"]))
        {
            yield return $"Falta {KafkaSection}:BootstrapServers.";
        }

        // Fuera de Development Kafka va cifrado: Plaintext se prohíbe. Ssl es el protocolo por omisión del bloque y exige CA, certificado y clave del cliente (mTLS, ADR-0254 D7).
        if (string.Equals(configuration[$"{KafkaSection}:SecurityProtocol"], "Plaintext", StringComparison.OrdinalIgnoreCase))
        {
            yield return $"{KafkaSection}:SecurityProtocol no puede ser Plaintext fuera de Development.";
            yield break;
        }

        foreach (var key in new[] { "SslCaLocation", "SslCertificateLocation", "SslKeyLocation" }.Where(key => string.IsNullOrWhiteSpace(configuration[$"{KafkaSection}:{key}"])))
        {
            yield return $"Falta {KafkaSection}:{key} (credencial de Kafka con SecurityProtocol Ssl).";
        }
    }

    private IEnumerable<string> LogawareProblems()
    {
        var section = $"{XmsOptions.SectionName}:Adapters:{AdapterCatalog.LogawareOrt06}";
        if (!configuration.GetValue<bool>($"{section}:Enabled"))
        {
            yield break;
        }

        // BaseUrl (la API) y LoginUrl (LO-01, en otro host) con la misma regla: presentes y nunca la propia máquina ni un simulador.
        foreach (var key in new[] { "BaseUrl", "LoginUrl" })
        {
            if (UrlProblem(section, key) is { } problem)
            {
                yield return problem;
            }
        }

        foreach (var key in new[] { "UsernameRef", "PasswordRef", "CompanyCodeRef" })
        {
            if (SecretProblem($"{section}:Credentials:{key}") is { } problem)
            {
                yield return problem;
            }
        }
    }

    private string? UrlProblem(string section, string key)
    {
        var url = configuration[$"{section}:{key}"];
        if (string.IsNullOrWhiteSpace(url))
        {
            return $"Falta {section}:{key} con el adaptador encendido.";
        }

        return LogawareBaseUrlRule.PointsToLocalOrSimulator(url)
            ? $"{section}:{key} apunta a la propia máquina o a un simulador: no se admite fuera de Development."
            : null;
    }

    private string? SecretProblem(string key)
    {
        var reference = configuration[key];
        if (!SecretReference.IsReference(reference))
        {
            return $"{key} debe ser una referencia (env:NOMBRE o file:/ruta), nunca el valor.";
        }

        try
        {
            _ = secrets.Resolve(reference!);
            return null;
        }
        catch (InvalidOperationException)
        {
            return $"{key}: la referencia «{reference}» no resuelve a ningún valor; inyecte el secreto en el entorno.";
        }
    }
}
