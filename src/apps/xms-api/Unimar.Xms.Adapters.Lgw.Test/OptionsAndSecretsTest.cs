using FluentAssertions;

namespace Unimar.Xms.Adapters.Lgw.Test;

public sealed class OptionsAndSecretsTest
{
    [Fact]
    public void Una_configuracion_completa_es_valida()
    {
        Kit.Options("http://localhost:18080").Problems().Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("no-es-una-url")]
    [InlineData("ftp://servidor")]
    public void Una_URL_base_que_no_es_http_o_https_absoluta_es_un_problema(string url)
    {
        Kit.Options(url).Problems().Should().ContainSingle().Which.Should().Contain("BaseUrl");
    }

    [Theory]
    [InlineData("https://logaware.example.com", true)]
    [InlineData("http://logaware.example.com", false)]
    [InlineData("http://10.0.0.5:8080", false)]
    [InlineData("http://localhost:8080", true)]
    [InlineData("http://LOCALHOST", true)]
    [InlineData("http://127.0.0.1:9000", true)]
    [InlineData("http://[::1]:9000", true)]
    [InlineData("http://xms.localhost", true)]
    [InlineData("http://evil-localhost.example.com", false)]
    public void El_http_solo_se_admite_en_loopback_y_el_resto_exige_https(string url, bool valid)
    {
        var problems = Kit.Options(url).Problems();

        problems.Should().HaveCount(valid ? 0 : 1);
        if (!valid)
        {
            problems.Single().Should().Contain("BaseUrl").And.Contain("https");
        }
    }

    [Theory]
    [InlineData("Login", "api/Login/Login-01")]
    [InlineData("Login", "http://otro-host/api/Login")]
    [InlineData("Customer", "https://otro-host/x")]
    [InlineData("Customer", "//otro-host/x")]
    [InlineData("Carrier", "https://otro-host/proveedores")]
    [InlineData("Carrier", "api/Provider/Provider-01")]
    [InlineData("TransportOrder", "/api/../x://y")]
    [InlineData("TransportOrder", "")]
    public void Una_ruta_que_no_es_relativa_hace_fallar_la_configuracion_con_la_clave(string endpoint, string path)
    {
        var options = Kit.Options("https://logaware.example.com", o =>
        {
            switch (endpoint)
            {
                case "Login": o.Endpoints.Login = path; break;
                case "Customer": o.Endpoints.Customer = path; break;
                case "Carrier": o.Endpoints.Carrier = path; break;
                default: o.Endpoints.TransportOrder = path; break;
            }
        });

        options.Problems().Should().ContainSingle().Which.Should().Contain($"Endpoints:{endpoint}").And.Contain("ruta relativa");
    }

    [Fact]
    public void Las_rutas_por_omision_son_relativas_y_validas()
    {
        Kit.Options("https://logaware.example.com").Problems().Should().BeEmpty();
    }

    [Fact]
    public void El_margen_de_expiracion_no_puede_ser_negativo_y_cero_es_valido()
    {
        Kit.Options("https://x.example.com", o => o.Session.ExpiryMargin = TimeSpan.FromSeconds(-1)).Problems()
            .Should().ContainSingle().Which.Should().Contain("Session:ExpiryMargin");
        Kit.Options("https://x.example.com", o => o.Session.ExpiryMargin = TimeSpan.Zero).Problems().Should().BeEmpty();
    }

    [Fact]
    public void Las_credenciales_deben_ser_referencias_nunca_el_valor()
    {
        var options = Kit.Options("http://localhost", o => o.Credentials = new LogawareCredentials { UsernameRef = "usuario", PasswordRef = "clave-en-claro" });

        options.Problems().Should().ContainSingle().Which.Should().Contain("referencias");
        options.Problems().Single().Should().NotContain("clave-en-claro");
    }

    [Fact]
    public void La_politica_de_sesion_y_la_cache_deben_ser_positivas()
    {
        Kit.Options("http://localhost", o => o.Session.RenewAfter = TimeSpan.Zero).Problems().Should().NotBeEmpty();
        Kit.Options("http://localhost", o => o.CustomerCacheTtl = TimeSpan.FromSeconds(-1)).Problems().Should().NotBeEmpty();
        Kit.Options("http://localhost", o => o.CarrierCacheTtl = TimeSpan.Zero).Problems().Should().ContainSingle().Which.Should().Contain("CarrierCacheTtl");
    }

    [Theory]
    [InlineData("env:ALGO", true)]
    [InlineData("file:/run/secrets/x", true)]
    [InlineData("env:", false)]
    [InlineData("file:", false)]
    [InlineData("valor-suelto", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Solo_son_referencias_las_que_tienen_esquema_y_destino(string? text, bool expected)
    {
        SecretReference.IsReference(text).Should().Be(expected);
    }

    [Fact]
    public void Una_referencia_env_se_resuelve_desde_el_entorno_y_una_file_desde_el_archivo()
    {
        var resolver = new EnvironmentFileSecretResolver(name => name == "X" ? "valor-env" : null, path => path == "/s/clave" ? "  valor-archivo \n" : null);

        resolver.Resolve("env:X").Should().Be("valor-env");
        resolver.Resolve("file:/s/clave").Should().Be("valor-archivo");
    }

    [Theory]
    [InlineData("env:NO_EXISTE")]
    [InlineData("file:/no/existe")]
    [InlineData("valor-suelto")]
    public void Una_referencia_que_no_resuelve_falla_sin_incluir_ningun_valor(string reference)
    {
        var resolver = new EnvironmentFileSecretResolver(_ => null, _ => null);

        FluentActions.Invoking(() => resolver.Resolve(reference)).Should().Throw<InvalidOperationException>().WithMessage("*no resuelve*");
    }

    [Fact]
    public void El_resolvedor_por_omision_lee_el_entorno_real_y_archivos_reales()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "secreto-de-archivo");
        try
        {
            EnvironmentFileSecretResolver.Default.Resolve($"file:{path}").Should().Be("secreto-de-archivo");
            FluentActions.Invoking(() => EnvironmentFileSecretResolver.Default.Resolve("env:XMS_VARIABLE_QUE_NO_EXISTE_NUNCA")).Should().Throw<InvalidOperationException>();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Crear_la_conexion_con_una_configuracion_invalida_falla_sin_secretos()
    {
        var runtime = Kit.Runtime(Kit.Options(string.Empty));

        FluentActions.Invoking(() => Kit.Connect(runtime)).Should().Throw<InvalidOperationException>().WithMessage("*LGW-ORT-06*BaseUrl*");
    }
}
