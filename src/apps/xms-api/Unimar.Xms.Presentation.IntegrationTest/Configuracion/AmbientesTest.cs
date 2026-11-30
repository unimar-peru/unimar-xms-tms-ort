using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Unimar.Xms.Adapters.Lgw;
using Unimar.Xms.Presentation.Configuration;
using Unimar.Xms.Presentation.IntegrationTest.Arquitectura;

namespace Unimar.Xms.Presentation.IntegrationTest.Configuracion;

/// <summary>
/// Los tres ambientes de XMS (Development, Uat y Production): cada uno carga su archivo, solo con lo no secreto, y ningún archivo de
/// configuración versionado lleva un secreto (S-43). Los secretos llegan por entorno.
/// </summary>
public sealed partial class AmbientesTest
{
    private static readonly string PresentationDirectory = Path.Combine(SolutionLayout.RootDirectory(), "Unimar.Xms.Presentation");

    [GeneratedRegex(@"(password|passwd|pwd|secret|api[-_]?key|private[-_]?key|access[-_]?token|bearer|^token$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretKey();

    [GeneratedRegex(@"(password|pwd)\s*=\s*[^;\s]|-----BEGIN [A-Z ]*PRIVATE KEY|^Bearer\s+\S|^eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretValue();

    private static IConfigurationRoot Load(string environment) => new ConfigurationBuilder()
        .SetBasePath(PresentationDirectory)
        .AddJsonFile("appsettings.json", optional: false)
        .AddJsonFile($"appsettings.{environment}.json", optional: false)
        .Build();

    private static IEnumerable<string> VersionedConfigFiles() =>
        Directory.EnumerateFiles(PresentationDirectory, "appsettings*.json")
            .Concat(Directory.EnumerateFiles(Path.Combine(PresentationDirectory, "config", "adapters"), "*.json"));

    /// <summary>Hojas de un JSON como (ruta con «:», valor).</summary>
    private static IEnumerable<(string Path, string Value)> Leaves(string json)
    {
        using var document = JsonDocument.Parse(json);
        var found = new List<(string, string)>();
        Walk(document.RootElement, string.Empty, found);
        return found;
    }

    private static void Walk(JsonElement element, string path, List<(string, string)> found)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    Walk(property.Value, path.Length == 0 ? property.Name : $"{path}:{property.Name}", found);
                }

                break;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    Walk(item, $"{path}:{index++}", found);
                }

                break;
            default:
                found.Add((path, element.ToString()));
                break;
        }
    }

    private static IReadOnlyList<string> SecretLeaks(string json) =>
    [
        .. Leaves(json)
            .Where(leaf => leaf.Value.Length > 0)
            .Where(leaf => (SecretKey().IsMatch(leaf.Path.Split(':')[^1]) && !SecretReference.IsReference(leaf.Value)) || SecretValue().IsMatch(leaf.Value))
            .Select(leaf => leaf.Path),
    ];

    [Theory]
    [InlineData("Development")]
    [InlineData("Uat")]
    [InlineData("Production")]
    public void Cada_ambiente_tiene_su_archivo_y_se_carga_sobre_el_base(string environment)
    {
        var configuration = Load(environment);

        configuration["Logging:LogLevel:Default"].Should().Be("Information");
        configuration["Logging:LogLevel:Microsoft.AspNetCore"].Should().Be("Warning");
        configuration["Messaging:Kafka:HandlerTimeout"].Should().Be("00:02:00", "el plazo del manejador lo hereda del archivo base");
    }

    [Theory]
    [InlineData("Uat")]
    [InlineData("Production")]
    public void Uat_y_Production_cierran_los_hosts_y_no_traen_ni_la_base_ni_Kafka_ni_LOGAWARE(string environment)
    {
        var configuration = Load(environment);

        configuration["AllowedHosts"].Should().BeNullOrEmpty("sin «*»: el host no arranca hasta que el entorno inyecte los hosts (ADR-0258 D3)");
        configuration["Logging:LogLevel:Microsoft.EntityFrameworkCore"].Should().Be("Warning");
        configuration.GetSection("ConnectionStrings").Exists().Should().BeFalse();
        configuration["Messaging:Kafka:BootstrapServers"].Should().BeNull();
        configuration["Xms:Adapters:LGW-ORT-06:BaseUrl"].Should().BeNull("la URL de LOGAWARE UAT/PROD la fija el entorno cuando LogAware la informe");
        configuration["Xms:Adapters:LGW-ORT-06:Enabled"].Should().BeNull();
    }

    [Fact]
    public void Development_no_puede_llamar_a_LOGAWARE_real_por_su_configuracion_por_defecto()
    {
        var configuration = Load("Development");

        LogawareBaseUrlRule.PointsToLocalOrSimulator(configuration["Xms:Adapters:LGW-ORT-06:BaseUrl"]).Should().BeTrue("apunta al simulador local");
        configuration["Xms:Adapters:LGW-ORT-06:Enabled"].Should().BeNull("el adaptador viene apagado");
    }

    [Fact]
    public void Existen_los_tres_archivos_de_ambiente()
    {
        foreach (var environment in new[] { "Development", "Uat", "Production" })
        {
            File.Exists(Path.Combine(PresentationDirectory, $"appsettings.{environment}.json")).Should().BeTrue(environment);
        }
    }

    [Fact]
    public void Ningun_archivo_de_configuracion_versionado_contiene_secretos()
    {
        var files = VersionedConfigFiles().ToList();
        files.Should().HaveCountGreaterThanOrEqualTo(5, "appsettings, tres ambientes y los adaptadores");

        foreach (var file in files)
        {
            SecretLeaks(File.ReadAllText(file)).Should().BeEmpty($"{Path.GetFileName(file)} no puede llevar secretos (S-43): van por entorno");
        }
    }

    [Theory]
    [InlineData("""{"ConnectionStrings":{"Xms":"Server=a;User Id=sa;Password=Abc123"}}""", "ConnectionStrings:Xms")]
    [InlineData("""{"Credentials":{"Password":"claveEnClaro"}}""", "Credentials:Password")]
    [InlineData("""{"Messaging":{"Kafka":{"SslKeyPassword":"x"}}}""", "Messaging:Kafka:SslKeyPassword")]
    [InlineData("""{"Auth":{"ApiKey":"abc"}}""", "Auth:ApiKey")]
    [InlineData("""{"Auth":{"Token":"abc"}}""", "Auth:Token")]
    [InlineData("""{"Cabecera":"Bearer abc.def"}""", "Cabecera")]
    [InlineData("""{"Llave":"-----BEGIN RSA PRIVATE KEY-----"}""", "Llave")]
    public void El_detector_de_secretos_atrapa_los_patrones_de_clave_y_valor(string json, string expectedPath)
    {
        SecretLeaks(json).Should().Contain(expectedPath);
    }

    [Theory]
    [InlineData("""{"Credentials":{"PasswordRef":"env:XMS_LGW_PASSWORD"}}""")]
    [InlineData("""{"Credentials":{"PasswordRef":"file:/run/secrets/xms"}}""")]
    [InlineData("""{"TokenPlacement":"AuthorizationHeader"}""")]
    [InlineData("""{"Messaging":{"Kafka":{"SslKeyPassword":""}}}""")]
    public void El_detector_acepta_referencias_nombres_inocuos_y_vacios(string json)
    {
        SecretLeaks(json).Should().BeEmpty();
    }
}
