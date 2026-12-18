using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Unimar.Xms.Adapters.Lgw;
using Unimar.Xms.Adapters.Lgw.Ort06;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Presentation.Configuration;

namespace Unimar.Xms.Presentation.IntegrationTest.Configuracion;

/// <summary>
/// La configuración de <c>LGW-ORT-06</c> (D-012, S-43): el archivo que viaja con el host es JSON, deja el adaptador apagado, lleva
/// las credenciales solo por referencia y el mismo modelo en YAML da los mismos valores.
/// </summary>
public sealed class ConfiguracionDeLogawareTest : IDisposable
{
    private const string Yaml = """
        Xms:
          Adapters:
            LGW-ORT-06:
              BaseUrl: "http://localhost:18080/test-api"
              LoginUrl: "http://localhost:18080/lms-mobile/api/LoginWebAPI"
              Credentials:
                UsernameRef: "env:XMS_LGW_USER"
                PasswordRef: "file:/run/secrets/xms-lgw-password"
                CompanyCodeRef: "env:XMS_LGW_COMPANY"
              Session:
                RenewAfter: "00:12:00"
                RejectedLoginCooldown: "00:05:00"
              WindowTolerance: "00:45:00"
              RateLimit:
                PermitsPerSecond: 2.5
                Burst: 4
                MaxWait: "00:00:12"
                DefaultPause: "00:00:20"
                MaxPause: "00:02:00"
              Defaults:
                Priority: MEDIA
              ContainerSpecs:
                40HC:
                  NominalVolumeM3: 76.3
                  EstimatedWeightKg: 21000
        """;

    private readonly string _directory = Directory.CreateTempSubdirectory("xms-lgw-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static IConfiguration Shipped() =>
        new ConfigurationBuilder().AddXmsAdapterFiles(Path.Combine(AppContext.BaseDirectory, "config", "adapters")).Build();

    private static Ort06Options Bind(IConfiguration configuration) =>
        configuration.GetSection("Xms:Adapters:LGW-ORT-06").Get<Ort06Options>()!;

    [Fact]
    public void El_archivo_que_viaja_con_el_host_deja_a_LGW_ORT_06_apagado_y_sin_URL_que_pone_el_entorno()
    {
        var configuration = Shipped();
        var settings = new AdapterSettingsCatalog(configuration.GetSection(XmsOptions.SectionName).Get<XmsOptions>()!).For(AdapterCatalog.LogawareOrt06);
        var options = Bind(configuration);

        settings.Enabled.Should().BeFalse("encenderlo es decisión del entorno, no del archivo");
        settings.CallTimeout.Should().Be(TimeSpan.FromSeconds(30));
        options.BaseUrl.Should().BeEmpty("la URL del TMS la pone el entorno");
        options.LoginUrl.Should().BeEmpty("la URL de LO-01 también la pone el entorno, nunca la real por omisión");
        options.Problems().Should().HaveCount(2).And.Contain(p => p.StartsWith("BaseUrl", StringComparison.Ordinal)).And.Contain(p => p.StartsWith("LoginUrl", StringComparison.Ordinal));
    }

    [Fact]
    public void Las_credenciales_del_archivo_son_referencias_y_nunca_valores()
    {
        var options = Bind(Shipped());

        SecretReference.IsReference(options.Credentials.UsernameRef).Should().BeTrue();
        SecretReference.IsReference(options.Credentials.PasswordRef).Should().BeTrue();
        options.Credentials.PasswordRef.Should().StartWith("env:");
        options.Credentials.CompanyCodeRef.Should().Be("env:XMS_LGW_COMPANY", "el código de compañía (UNITST en pruebas) lo pone el entorno");
    }

    [Fact]
    public void Con_la_URL_del_entorno_la_configuracion_es_valida_y_trae_la_politica_propuesta()
    {
        var configuration = new ConfigurationBuilder()
            .AddXmsAdapterFiles(Path.Combine(AppContext.BaseDirectory, "config", "adapters"))
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Xms:Adapters:LGW-ORT-06:BaseUrl"] = "https://tms.invalid/test-api",
                ["Xms:Adapters:LGW-ORT-06:LoginUrl"] = "https://lms.tms.invalid/lms-mobile/api/LoginWebAPI",
            })
            .Build();

        var options = Bind(configuration);

        options.Problems().Should().BeEmpty();
        options.Session.RenewAfter.Should().Be(TimeSpan.FromMinutes(15), "renovación si no se puede leer el exp del token de 30 minutos (propuesta)");
        options.Session.RejectedLoginCooldown.Should().Be(TimeSpan.FromMinutes(15), "enfriamiento tras un rechazo de credenciales (propuesta)");
        options.CustomerCacheTtl.Should().Be(TimeSpan.FromDays(1), "caché diaria de CLI-01 (R-09)");
        options.CarrierCacheTtl.Should().Be(TimeSpan.FromDays(1), "caché diaria de PRO-01 (D-061)");
        options.Endpoints.Customer.Should().Be("/api/Client/Client-01", "ruta del Swagger");
        options.Endpoints.Carrier.Should().Be("/api/Supplier/Supplier-01", "ruta del Swagger");
        options.WindowTolerance.Should().Be(TimeSpan.FromMinutes(60));
        options.Defaults.Priority.Should().Be("BAJA");
        options.Endpoints.TransportOrder.Should().Be("/api/TransportOrder/TransportOrder-06");
        options.SpecOf("40rh")!.NominalVolumeM3.Should().Be(67.3m, "sin distinguir mayúsculas");
        foreach (var iso in new[] { "20DV", "40DV", "40RF" })
        {
            options.SpecOf(iso).Should().NotBeNull($"SIL manda {iso} (tamaño + tipo, D-056): sin ficha la orden se rechaza por peso");
        }
        options.SpecOf("40RH")!.EstimatedWeightKg.Should().Be(22000m, "D-056: SIL no trae el peso y lo estima R-05 por tipo (propuesta)");
        options.Defaults.EmptyPickupLead.Should().Be(TimeSpan.FromHours(4), "D-056: retiro del vacío estimado desde el llenado (propuesta)");
        options.Defaults.PortEntryLead.Should().Be(TimeSpan.FromHours(6), "D-056: ingreso a puerto estimado desde el llenado (propuesta)");
    }

    [Fact]
    public void El_mismo_modelo_en_YAML_da_los_mismos_valores_tipados()
    {
        File.WriteAllText(Path.Combine(_directory, "LGW-ORT-06.yaml"), Yaml);
        var options = Bind(new ConfigurationBuilder().AddXmsAdapterFiles(_directory).Build());

        options.BaseUrl.Should().Be("http://localhost:18080/test-api");
        options.LoginUrl.Should().Be("http://localhost:18080/lms-mobile/api/LoginWebAPI");
        options.Credentials.CompanyCodeRef.Should().Be("env:XMS_LGW_COMPANY");
        options.Session.RenewAfter.Should().Be(TimeSpan.FromMinutes(12));
        options.Session.RejectedLoginCooldown.Should().Be(TimeSpan.FromMinutes(5));
        options.WindowTolerance.Should().Be(TimeSpan.FromMinutes(45));
        options.Defaults.Priority.Should().Be("MEDIA");
        options.Credentials.PasswordRef.Should().Be("file:/run/secrets/xms-lgw-password");
        options.RateLimit.PermitsPerSecond.Should().Be(2.5);
        options.RateLimit.Burst.Should().Be(4);
        options.RateLimit.MaxWait.Should().Be(TimeSpan.FromSeconds(12));
        options.RateLimit.DefaultPause.Should().Be(TimeSpan.FromSeconds(20));
        options.RateLimit.MaxPause.Should().Be(TimeSpan.FromMinutes(2));
        options.SpecOf("40HC")!.EstimatedWeightKg.Should().Be(21000m);
        options.Problems().Should().BeEmpty();
    }

    [Fact]
    public void El_limite_de_llamadas_del_archivo_es_la_propuesta_conservadora_y_es_valido()
    {
        var limit = Bind(Shipped()).RateLimit;

        limit.Problems().Should().BeEmpty();
        limit.PermitsPerSecond.Should().Be(5, "propuesta, por confirmar con LogAware (SP-XMS-10)");
        limit.Burst.Should().Be(5);
        limit.MaxWait.Should().Be(TimeSpan.FromSeconds(30));
        limit.DefaultPause.Should().Be(TimeSpan.FromSeconds(30));
        limit.MaxPause.Should().Be(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void Un_limite_invalido_en_la_configuracion_se_reporta_con_su_clave_antes_de_llamar()
    {
        var configuration = new ConfigurationBuilder()
            .AddXmsAdapterFiles(Path.Combine(AppContext.BaseDirectory, "config", "adapters"))
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Xms:Adapters:LGW-ORT-06:BaseUrl"] = "https://tms.invalid",
                ["Xms:Adapters:LGW-ORT-06:LoginUrl"] = "https://lms.tms.invalid/lms-mobile/api/LoginWebAPI",
                ["Xms:Adapters:LGW-ORT-06:RateLimit:PermitsPerSecond"] = "0",
            })
            .Build();

        Bind(configuration).Problems().Should().ContainSingle().Which.Should().Contain("RateLimit:PermitsPerSecond");
    }

    [Fact]
    public void LGW_ORT_06_con_dos_formatos_hace_fallar_el_arranque()
    {
        File.WriteAllText(Path.Combine(_directory, "LGW-ORT-06.yaml"), Yaml);
        File.WriteAllText(Path.Combine(_directory, "LGW-ORT-06.json"), "{}");

        FluentActions.Invoking(() => new ConfigurationBuilder().AddXmsAdapterFiles(_directory).Build()).Should().Throw<InvalidOperationException>().WithMessage("*un solo formato*LGW-ORT-06*");
    }

    [Fact]
    public void Ningun_archivo_de_configuracion_que_viaja_contiene_una_credencial_en_claro()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "config", "adapters");

        foreach (var file in Directory.EnumerateFiles(directory))
        {
            var text = File.ReadAllText(file);
            text.Should().NotContainEquivalentOf("password\": \"", $"{Path.GetFileName(file)}: S-43");
            text.Should().NotContainEquivalentOf("token\": \"");
        }
    }
}
