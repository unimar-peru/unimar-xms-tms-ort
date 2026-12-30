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
                Priority: ALTA
              ConsolidatedShipmentTypes: [LCL]
              CustomsOffices:
                PEPAI: 046
              CustomsRegimes:
                EXPO: 40
              ContainerSpecs:
                40HC:
                  NominalVolumeM3: 76.3
                  EstimatedWeightKg: 21000
                  EmptyWeightKg: 3900
        """;

    private readonly string _directory = Directory.CreateTempSubdirectory("xms-lgw-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static IConfiguration Shipped() =>
        new ConfigurationBuilder().AddXmsAdapterFiles(Path.Combine(AppContext.BaseDirectory, "config", "adapters")).Build();

    private static Ort06Options Bind(IConfiguration configuration) =>
        configuration.GetSection("Xms:Adapters:LGW-ORT-06").Get<Ort06Options>()!;

    [Fact]
    public void El_archivo_del_host_exige_correo_de_contacto_y_el_entorno_puede_apagarlo()
    {
        var relaxed = new ConfigurationBuilder()
            .AddConfiguration(Shipped())
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Xms:Adapters:LGW-ORT-06:RequireContactMail"] = "false" })
            .Build();

        Shipped()["Xms:Adapters:LGW-ORT-06:RequireContactMail"].Should().NotBeNull("la opción se ve en el archivo");
        Bind(Shipped()).RequireContactMail.Should().BeTrue();
        Bind(relaxed).RequireContactMail.Should().BeFalse();
    }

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
        options.Defaults.Priority.Should().Be("MEDIA", "F-015 del seguimiento v0.2");
        options.Defaults.Modality.Should().Be("F", "F-008 del seguimiento v0.2");
        options.ConsolidatedShipmentTypes.Should().BeEquivalentTo("LCL", "LCL-LCL", "CONS-TERRESTRE", "CONS-AEREO");
        options.Endpoints.TransportOrder.Should().Be("/api/TransportOrder/TransportOrder-06");
        options.SpecOf("40rh")!.NominalVolumeM3.Should().Be(67.3m, "sin distinguir mayúsculas");
        foreach (var iso in new[] { "20DV", "20HC", "20RF", "20RH", "40DV", "40HC", "40RF", "40RH" })
        {
            options.SpecOf(iso).Should().NotBeNull($"SIL manda {iso} (tamaño + tipo, D-056): sin ficha la orden se rechaza por peso");
        }
        options.Defaults.EmptyPickupLead.Should().Be(TimeSpan.FromHours(4), "D-056: retiro del vacío estimado desde el llenado (propuesta)");
        options.Defaults.PortEntryLead.Should().Be(TimeSpan.FromHours(6), "D-056: ingreso a puerto estimado desde el llenado (propuesta)");
    }

    [Fact]
    public void El_archivo_trae_la_aduana_de_los_dos_puertos_de_embarque_y_el_regimen_de_la_exportacion()
    {
        var options = Bind(Shipped());

        options.CustomsOffices.Should().BeEquivalentTo(new Dictionary<string, string> { ["PECLL"] = "118", ["PEPAI"] = "046" });
        options.CustomsRegimes.Should().BeEquivalentTo(new Dictionary<string, string> { ["EXPO"] = "40" });
    }

    [Fact]
    public void El_entorno_puede_anadir_la_aduana_de_otro_puerto()
    {
        var options = Bind(new ConfigurationBuilder()
            .AddXmsAdapterFiles(Path.Combine(AppContext.BaseDirectory, "config", "adapters"))
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Xms:Adapters:LGW-ORT-06:CustomsOffices:XXTST"] = "999" })
            .Build());

        options.CustomsOfficeOf("xxtst").Should().Be("999");
        options.CustomsOfficeOf("PECLL").Should().Be("118");
    }

    [Fact]
    public void El_archivo_envia_los_17_datos_registrados_en_el_TMS_una_sola_vez_y_el_entorno_puede_anadir_otro()
    {
        var added = new ConfigurationBuilder()
            .AddXmsAdapterFiles(Path.Combine(AppContext.BaseDirectory, "config", "adapters"))
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Xms:Adapters:LGW-ORT-06:AdditionalData:17"] = "dato18" })
            .Build();

        string[] registered = [.. Enumerable.Range(1, 17).Select(position => $"dato{position:00}")];
        Bind(Shipped()).AdditionalDataToSend.Should().Equal(registered);
        Bind(added).AdditionalDataToSend.Should().Equal(registered.Append("dato18"));
        new Ort06Options().AdditionalDataToSend.Should().Equal(registered);
    }

    [Theory]
    [InlineData("40DV", 3800, 28700)]
    [InlineData("40GP", 3800, 28700)]   // supuesto: el mismo seco estándar que 40DV
    [InlineData("40HC", 4000, 28600)]
    [InlineData("40RH", 4800, 29000)]
    [InlineData("40RF", 4800, 29000)]
    [InlineData("20DV", 2300, 28200)]
    [InlineData("20GP", 2300, 28200)]   // supuesto: el mismo seco estándar que 20DV
    [InlineData("20HC", 2500, 28200)]
    [InlineData("20RF", 3100, 27500)]
    [InlineData("20RH", 3100, 27500)]
    public void El_archivo_trae_por_contenedor_la_tara_y_la_carga_maxima_que_dio_el_negocio(string iso, int empty, int full)
    {
        var spec = Bind(Shipped()).SpecOf(iso);

        spec.Should().NotBeNull();
        spec!.EmptyWeightKg.Should().Be(empty);
        spec.EstimatedWeightKg.Should().Be(full, "SIL no trae el peso (D-056): es la carga máxima, sin sumar la tara");
    }

    [Fact]
    public void Los_diez_tipos_del_archivo_tienen_peso_de_vacio_y_volumen_nominal()
    {
        var options = Bind(Shipped());

        options.ContainerSpecs.Should().HaveCount(10).And.OnlyContain(spec => spec.Value.EmptyWeightKg != null);
        options.SpecOf("20RF")!.NominalVolumeM3.Should().Be(28.3m).And.Be(options.SpecOf("20RH")!.NominalVolumeM3);
        options.SpecOf("20HC")!.NominalVolumeM3.Should().Be(37.4m, "supuesto: medidas internas estándar, 5.898 × 2.352 × 2.698 m");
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
        options.Defaults.Priority.Should().Be("ALTA");
        options.ConsolidatedShipmentTypes.Should().Equal("LCL");
        options.Credentials.PasswordRef.Should().Be("file:/run/secrets/xms-lgw-password");
        options.RateLimit.PermitsPerSecond.Should().Be(2.5);
        options.RateLimit.Burst.Should().Be(4);
        options.RateLimit.MaxWait.Should().Be(TimeSpan.FromSeconds(12));
        options.RateLimit.DefaultPause.Should().Be(TimeSpan.FromSeconds(20));
        options.RateLimit.MaxPause.Should().Be(TimeSpan.FromMinutes(2));
        options.SpecOf("40HC")!.EstimatedWeightKg.Should().Be(21000m);
        options.CustomsOfficeOf("PEPAI").Should().Be("046", "es texto: el cero se conserva aunque el YAML no lleve comillas");
        options.CustomsRegimeOf("EXPO").Should().Be("40");
        options.SpecOf("40HC")!.EmptyWeightKg.Should().Be(3900m, "el peso del vacío se define solo con configuración");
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
    public void El_cupo_del_archivo_es_el_que_informo_el_area_usuaria_sesenta_llamadas_por_hora()
    {
        var quota = Bind(Shipped()).Quota;

        quota.Problems(callsPerOrder: 5).Should().BeEmpty();
        quota.Limit.Should().Be(60);
        quota.Window.Should().Be(TimeSpan.FromHours(1));
        quota.PauseWithoutRetryAfter.Should().Be(TimeSpan.FromMinutes(10));
    }

    [Fact]
    public void Sin_cupo_en_la_configuracion_el_adaptador_de_LOGAWARE_conserva_el_suyo()
    {
        var quota = Bind(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Xms:Adapters:LGW-ORT-06:BaseUrl"] = "https://tms.invalid" })
            .Build()).Quota;

        quota.Limit.Should().Be(60);
        quota.Window.Should().Be(TimeSpan.FromHours(1));
        quota.PauseWithoutRetryAfter.Should().Be(TimeSpan.FromMinutes(10));
    }

    [Fact]
    public void La_variable_de_entorno_del_cupo_cambia_solo_el_limite()
    {
        // El prefijo aísla la prueba; lo que sigue es el nombre que usa el despliegue.
        const string Prefix = "XMS_PRUEBA_CUPO_";
        const string Variable = Prefix + "Xms__Adapters__LGW-ORT-06__Quota__Limit";
        Environment.SetEnvironmentVariable(Variable, "120");
        try
        {
            var quota = Bind(new ConfigurationBuilder()
                .AddXmsAdapterFiles(Path.Combine(AppContext.BaseDirectory, "config", "adapters"))
                .AddEnvironmentVariables(Prefix)
                .Build()).Quota;

            quota.Limit.Should().Be(120);
            quota.Window.Should().Be(TimeSpan.FromHours(1));
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, null);
        }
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
