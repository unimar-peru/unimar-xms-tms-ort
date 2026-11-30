using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Unimar.Xms.Presentation.Observability;
using Unimar.Xms.Presentation.IntegrationTest.Support;

namespace Unimar.Xms.Presentation.IntegrationTest.Seguridad;

/// <summary>
/// ADR-0258 con el host real: fuera de Development, hosts declarados (D3, V1 y V2), sondas con host permitido sin rutas
/// eximidas (D4), redirección 308 a HTTPS (D1, V5) y HSTS con rampa (D5). En Development nada de esto estorba.
/// </summary>
public sealed class BordeHttpTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private static readonly string Declared = $"{ProductionHost.PublicHost};{ProductionHost.ProbeHost}";

    private static HttpClient ClientFor(ProductionHost host, string scheme, string hostName) => host.CreateClient(
        new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"{scheme}://{hostName}"), AllowAutoRedirect = false });

    [Theory]
    [InlineData("*")]
    [InlineData("")]
    [InlineData("xms.example.com;*")]
    public void Fuera_de_Development_con_AllowedHosts_comodin_o_vacio_el_host_no_arranca_y_dice_que_inyectar(string allowedHosts)
    {
        using var host = new ProductionHost(allowedHosts);

        var start = () => { _ = host.Server; };

        start.Should().Throw<StartupFailureException>().WithMessage("*OptionsValidationException*AllowedHosts*ASPNETCORE_ENVIRONMENT=Production*ADR-0258 D3*");
    }

    [Fact]
    public void Fuera_de_Development_sin_AllowedHosts_declarado_el_host_no_arranca()
    {
        using var host = new ProductionHost(allowedHosts: null);

        var start = () => { _ = host.Server; };

        start.Should().Throw<StartupFailureException>().WithMessage("*AllowedHosts*");
    }

    [Fact]
    public async Task Un_host_no_declarado_recibe_400_y_uno_declarado_recibe_200()
    {
        using var host = new ProductionHost(Declared);

        using var rejected = await ClientFor(host, "https", "atacante.example").GetAsync(new Uri("/health", UriKind.Relative), Cancel);
        using var accepted = await ClientFor(host, "https", ProductionHost.PublicHost).GetAsync(new Uri("/health", UriKind.Relative), Cancel);

        rejected.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        accepted.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("/health", HttpStatusCode.OK)]
    [InlineData("/health/ready", HttpStatusCode.ServiceUnavailable)]
    public async Task Las_sondas_con_el_host_de_sonda_declarado_llegan_al_endpoint_sin_ruta_eximida(string path, HttpStatusCode expected)
    {
        using var host = new ProductionHost(Declared);

        // 503 en /health/ready porque la base y Kafka están caídos a propósito: lo que importa es que NO es un 400 del filtro.
        using var response = await ClientFor(host, "https", ProductionHost.ProbeHost).GetAsync(new Uri(path, UriKind.Relative), Cancel);

        response.StatusCode.Should().Be(expected);
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/health/ready")]
    public async Task Las_sondas_con_un_host_no_declarado_reciben_400_porque_no_hay_rutas_eximidas(string path)
    {
        using var host = new ProductionHost(ProductionHost.PublicHost);

        using var response = await ClientFor(host, "https", ProductionHost.ProbeHost).GetAsync(new Uri(path, UriKind.Relative), Cancel);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Por_HTTPS_la_respuesta_lleva_HSTS_con_la_rampa_de_300_segundos_sin_preload()
    {
        using var host = new ProductionHost(Declared);

        using var response = await ClientFor(host, "https", ProductionHost.PublicHost).GetAsync(new Uri("/health", UriKind.Relative), Cancel);

        response.Headers.GetValues("Strict-Transport-Security").Single().Should().Be("max-age=300; includeSubDomains");
    }

    [Fact]
    public async Task La_rampa_de_HSTS_se_sube_por_configuracion()
    {
        using var host = new ProductionHost(Declared, new Dictionary<string, string> { ["Hsts:MaxAgeSeconds"] = "31536000" });

        using var response = await ClientFor(host, "https", ProductionHost.PublicHost).GetAsync(new Uri("/health", UriKind.Relative), Cancel);

        response.Headers.GetValues("Strict-Transport-Security").Single().Should().Be("max-age=31536000; includeSubDomains");
    }

    [Theory]
    [InlineData("299")]
    [InlineData("31536001")]
    public void Un_max_age_de_HSTS_fuera_de_la_rampa_impide_arrancar(string maxAge)
    {
        using var host = new ProductionHost(Declared, new Dictionary<string, string> { ["Hsts:MaxAgeSeconds"] = maxAge });

        var start = () => { _ = host.Server; };

        start.Should().Throw<StartupFailureException>().WithMessage("*Hsts:MaxAgeSeconds*ADR-0258 D5*");
    }

    [Fact]
    public async Task Por_HTTP_con_puerto_HTTPS_conocido_redirige_con_308_a_HTTPS()
    {
        using var host = new ProductionHost(Declared, new Dictionary<string, string> { ["HTTPS_PORT"] = "443" });

        using var response = await ClientFor(host, "http", ProductionHost.PublicHost).GetAsync(new Uri("/health", UriKind.Relative), Cancel);

        response.StatusCode.Should().Be(HttpStatusCode.PermanentRedirect);
        response.Headers.Location.Should().Be(new Uri($"https://{ProductionHost.PublicHost}/health"));
    }

    [Fact]
    public async Task Por_HTTP_la_respuesta_no_lleva_HSTS()
    {
        using var host = new ProductionHost(Declared);

        using var response = await ClientFor(host, "http", ProductionHost.PublicHost).GetAsync(new Uri("/health", UriKind.Relative), Cancel);

        response.Headers.Contains("Strict-Transport-Security").Should().BeFalse();
    }

    [Fact]
    public async Task En_Development_cualquier_host_se_atiende_sin_redireccion_ni_HSTS()
    {
        using var host = new ProductionHost("*", new Dictionary<string, string> { ["HTTPS_PORT"] = "443" }, environment: "Development");

        using var response = await ClientFor(host, "http", "cualquiera.example").GetAsync(new Uri("/health", UriKind.Relative), Cancel);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.Contains("Strict-Transport-Security").Should().BeFalse();
    }
}
