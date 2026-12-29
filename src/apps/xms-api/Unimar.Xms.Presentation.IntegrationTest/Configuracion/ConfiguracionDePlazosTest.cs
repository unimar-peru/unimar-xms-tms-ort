using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Unimar.Xms.Adapters.Lgw.Ort06;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Presentation.Configuration;

namespace Unimar.Xms.Presentation.IntegrationTest.Configuracion;

/// <summary>
/// Los plazos que viajan con el host (D-034): <c>Messaging:Kafka:HandlerTimeout</c> está fijado de forma explícita y cubre espera del
/// limitador + plazo HTTP + margen de <c>LGW-ORT-06</c>; y un host con valores incoherentes no arranca, con los tres valores en el mensaje.
/// </summary>
public sealed class ConfiguracionDePlazosTest
{
    private static IConfiguration Shipped() =>
        new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"))
            .AddXmsAdapterFiles(Path.Combine(AppContext.BaseDirectory, "config", "adapters"))
            .Build();

    [Fact]
    public void El_plazo_del_manejador_viaja_explicito_y_no_es_el_valor_por_omision_del_paquete()
    {
        var configured = Shipped()["Messaging:Kafka:HandlerTimeout"];

        configured.Should().NotBeNull("D-034: el plazo del manejador no se deja al valor por omisión del paquete (30 s)");
        TimeSpan.Parse(configured!, System.Globalization.CultureInfo.InvariantCulture).Should().Be(TimeSpan.FromSeconds(120), "OrderTimeout 90 s + margen 10 s = 100 s, con holgura: D-035");
    }

    [Fact]
    public void El_plazo_que_viaja_cubre_la_espera_del_limitador_mas_el_plazo_HTTP_mas_el_margen_de_LGW_ORT_06()
    {
        var configuration = Shipped();
        var handler = TimeSpan.Parse(configuration["Messaging:Kafka:HandlerTimeout"]!, System.Globalization.CultureInfo.InvariantCulture);
        var options = configuration.GetSection("Xms:Adapters:LGW-ORT-06").Get<Ort06Options>()!;
        var settings = new AdapterSettingsCatalog(configuration.GetSection(XmsOptions.SectionName).Get<XmsOptions>()!).For(AdapterCatalog.LogawareOrt06);
        var budget = new ProviderCallBudget(AdapterCatalog.LogawareOrt06, options.RateLimit.MaxWait, "Xms:Adapters:LGW-ORT-06:RateLimit:MaxWait", settings.CallTimeout, Ort06AdapterModule.MaxCallsPerOrder, settings.OrderTimeout);

        HandlerTimeoutPolicy.Problems(handler, [budget]).Should().BeEmpty();
        budget.Effective.Should().Be(TimeSpan.FromSeconds(90), "el tope de la orden acota las cinco llamadas (peor caso 300 s)");
    }

    [Fact]
    public void El_plazo_que_viaja_cubre_cinco_llamadas_solo_gracias_al_tope_de_la_orden()
    {
        var configuration = Shipped();
        var handler = TimeSpan.Parse(configuration["Messaging:Kafka:HandlerTimeout"]!, System.Globalization.CultureInfo.InvariantCulture);
        var options = configuration.GetSection("Xms:Adapters:LGW-ORT-06").Get<Ort06Options>()!;
        var settings = new AdapterSettingsCatalog(configuration.GetSection(XmsOptions.SectionName).Get<XmsOptions>()!).For(AdapterCatalog.LogawareOrt06);
        var sinTope = new ProviderCallBudget(AdapterCatalog.LogawareOrt06, options.RateLimit.MaxWait, "Xms:Adapters:LGW-ORT-06:RateLimit:MaxWait", settings.CallTimeout, Ort06AdapterModule.MaxCallsPerOrder, TimeSpan.FromHours(1));

        HandlerTimeoutPolicy.Problems(handler, [sinTope]).Should().ContainSingle("sin OrderTimeout el peor caso (5 × 60 s) no cabe en el manejador");
    }

    [Fact]
    public void Con_la_configuracion_que_viaja_el_host_arranca_y_el_bloque_acepta_el_plazo_dentro_de_MaxPollInterval()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in new Dictionary<string, string>
            {
                ["ConnectionStrings:Xms"] = "Server=nunca-se-abre;Database=x;Integrated Security=true;TrustServerCertificate=true",
                ["Messaging:Kafka:BootstrapServers"] = "localhost:1",
                ["Messaging:Kafka:SecurityProtocol"] = "Plaintext",
                ["Messaging:Kafka:AllowPlaintext"] = "true",
                ["Xms:Adapters:LGW-ORT-06:Enabled"] = "true",
                ["Xms:Adapters:LGW-ORT-06:BaseUrl"] = "http://localhost:1",
                ["Xms:Adapters:LGW-ORT-06:LoginUrl"] = "http://localhost:1/lms-mobile/api/LoginWebAPI",
            })
            {
                builder.UseSetting(key, value);
            }
        });

        var start = () => { _ = factory.Server; };

        start.Should().NotThrow("120 s cubre min(90, 4 × 60) + 10 y (3 + 1) × 120 s + backoff (≈ 8,1 min) cabe en MaxPollInterval (10 min)");
    }

    [Fact]
    public void Un_host_con_LGW_ORT_06_encendido_y_un_plazo_de_manejador_incoherente_no_arranca_y_dice_los_tres_valores()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in new Dictionary<string, string>
            {
                ["ConnectionStrings:Xms"] = "Server=nunca-se-abre;Database=x;Integrated Security=true;TrustServerCertificate=true",
                ["Messaging:Kafka:BootstrapServers"] = "localhost:1",
                ["Messaging:Kafka:SecurityProtocol"] = "Plaintext",
                ["Messaging:Kafka:AllowPlaintext"] = "true",
                ["Messaging:Kafka:HandlerTimeout"] = "00:00:30",
                ["Xms:Adapters:LGW-ORT-06:Enabled"] = "true",
                ["Xms:Adapters:LGW-ORT-06:BaseUrl"] = "http://localhost:1",
                ["Xms:Adapters:LGW-ORT-06:LoginUrl"] = "http://localhost:1/lms-mobile/api/LoginWebAPI",
                ["Xms:Adapters:LGW-ORT-06:RateLimit:MaxWait"] = "00:00:30",
                ["Xms:Adapters:LGW-ORT-06:CallTimeout"] = "00:00:30",
                ["Xms:Adapters:LGW-ORT-06:OrderTimeout"] = "00:01:30",
            })
            {
                builder.UseSetting(key, value);
            }
        });

        var start = () => { _ = factory.Server; };

        start.Should().Throw<InvalidOperationException>()
            .WithMessage("*Messaging:Kafka:HandlerTimeout (00:00:30)*Xms:Adapters:LGW-ORT-06:OrderTimeout (00:01:30)*Xms:Adapters:LGW-ORT-06:RateLimit:MaxWait (00:00:30)*Xms:Adapters:LGW-ORT-06:CallTimeout (00:00:30)*margen*");
    }
}
