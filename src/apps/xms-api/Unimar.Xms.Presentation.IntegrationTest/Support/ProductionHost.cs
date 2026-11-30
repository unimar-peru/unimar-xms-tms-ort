using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Unimar.Xms.Presentation.IntegrationTest.Support;

/// <summary>
/// Host real de XMS con <c>ASPNETCORE_ENVIRONMENT</c> distinto de Development (por omisión Production), para probar el borde
/// HTTP fuera de la estación de trabajo (ADR-0258). La base y Kafka son inalcanzables a propósito: aquí solo se prueba el
/// borde; <c>/health</c> no los consulta y <c>/health/ready</c> responde 503 con ellos caídos, que es distinto de un 400 del
/// filtro de hosts.
/// </summary>
public sealed class ProductionHost(string? allowedHosts, IReadOnlyDictionary<string, string>? extra = null, string environment = "Production")
    : WebApplicationFactory<Program>
{
    public const string PublicHost = "xms.example.com";
    public const string ProbeHost = "xms-api.xms.svc";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment(environment);

        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:Xms"] = "Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true;Connect Timeout=2",
            ["Messaging:Kafka:BootstrapServers"] = "localhost:1",
            ["Messaging:Kafka:SslCaLocation"] = "/run/secrets/kafka/ca.pem",
            ["Messaging:Kafka:SslCertificateLocation"] = "/run/secrets/kafka/cert.pem",
            ["Messaging:Kafka:SslKeyLocation"] = "/run/secrets/kafka/key.pem",
        };
        if (allowedHosts is not null)
        {
            settings["AllowedHosts"] = allowedHosts;
        }

        foreach (var (key, value) in extra ?? new Dictionary<string, string>())
        {
            settings[key] = value;
        }

        // UseSetting y no ConfigureAppConfiguration: Program lee la configuración al registrar los servicios, antes de Build().
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }
    }
}
