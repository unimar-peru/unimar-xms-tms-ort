using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Unimar.Xms.Adapters.Lgw;
using Unimar.Xms.Presentation.Bootstrapping;
using Unimar.Xms.Presentation.Configuration;
using Unimar.Xms.Presentation.IntegrationTest.Support;
using Unimar.Xms.Presentation.Observability;

namespace Unimar.Xms.Presentation.IntegrationTest.Configuracion;

/// <summary>
/// Guarda de arranque de Uat y Production (S-43): sin secreto requerido o con LOGAWARE apuntando a la propia máquina o a un simulador,
/// el host no arranca; con todo inyectado, arranca. En Development no se exige nada.
/// </summary>
public sealed class ManagedEnvironmentGuardTest
{
    private const string Section = "Xms:Adapters:LGW-ORT-06";

    private static readonly Dictionary<string, string?> Complete = new()
    {
        ["ConnectionStrings:Xms"] = "Server=db.interno;Database=unimar_xms;Integrated Security=true",
        ["Messaging:Kafka:BootstrapServers"] = "kafka.interno:9093",
        ["Messaging:Kafka:SslCaLocation"] = "/run/secrets/kafka/ca.pem",
        ["Messaging:Kafka:SslCertificateLocation"] = "/run/secrets/kafka/cert.pem",
        ["Messaging:Kafka:SslKeyLocation"] = "/run/secrets/kafka/key.pem",
    };

    private static readonly Dictionary<string, string?> LogawareOn = new()
    {
        [$"{Section}:Enabled"] = "true",
        [$"{Section}:BaseUrl"] = "https://api.logaware.example/test-api",
        [$"{Section}:LoginUrl"] = "https://lms.logaware.example/lms-mobile/api/LoginWebAPI",
        [$"{Section}:Credentials:UsernameRef"] = "env:XMS_LGW_USER",
        [$"{Section}:Credentials:PasswordRef"] = "env:XMS_LGW_PASSWORD",
        [$"{Section}:Credentials:CompanyCodeRef"] = "env:XMS_LGW_COMPANY",
    };

    private static readonly EnvironmentFileSecretResolver AllSecrets = new(_ => "valor", _ => "valor");
    private static readonly EnvironmentFileSecretResolver NoSecrets = new(_ => null, _ => null);

    private static IConfiguration Config(params Dictionary<string, string?>[] layers)
    {
        var builder = new ConfigurationBuilder();
        foreach (var layer in layers)
        {
            builder.AddInMemoryCollection(layer);
        }

        return builder.Build();
    }

    private static Dictionary<string, string?> With(Dictionary<string, string?> source, string key, string? value) =>
        new(source) { [key] = value };

    private static IReadOnlyList<string> Problems(IConfiguration configuration, ISecretResolver secrets) =>
        new ManagedEnvironmentGuard(configuration, secrets).Problems();

    [Fact]
    public void Con_todo_inyectado_y_LOGAWARE_apagado_no_hay_problemas()
    {
        Problems(Config(Complete), NoSecrets).Should().BeEmpty();
    }

    [Fact]
    public void Con_LOGAWARE_encendido_en_https_publico_y_credenciales_resueltas_no_hay_problemas()
    {
        Problems(Config(Complete, LogawareOn), AllSecrets).Should().BeEmpty();
    }

    [Theory]
    [InlineData("ConnectionStrings:Xms", "ConnectionStrings:Xms")]
    [InlineData("Messaging:Kafka:BootstrapServers", "BootstrapServers")]
    [InlineData("Messaging:Kafka:SslCaLocation", "SslCaLocation")]
    [InlineData("Messaging:Kafka:SslCertificateLocation", "SslCertificateLocation")]
    [InlineData("Messaging:Kafka:SslKeyLocation", "SslKeyLocation")]
    public void Un_secreto_de_base_o_Kafka_ausente_se_nombra(string key, string expected)
    {
        Problems(Config(With(Complete, key, null)), AllSecrets).Should().ContainSingle().Which.Should().Contain(expected);
    }

    [Theory]
    [InlineData("Plaintext")]
    [InlineData("plaintext")]
    public void Kafka_Plaintext_se_prohibe_en_ambiente_gestionado_y_se_nombra_la_clave(string protocol)
    {
        var plaintext = new Dictionary<string, string?>(Complete) { ["Messaging:Kafka:SecurityProtocol"] = protocol, ["Messaging:Kafka:AllowPlaintext"] = "true" };

        Problems(Config(plaintext), AllSecrets).Should().ContainSingle().Which.Should().Contain("Messaging:Kafka:SecurityProtocol").And.Contain("Plaintext");
    }

    [Theory]
    [InlineData("http://127.0.0.1:18080")]
    [InlineData("http://localhost:18080")]
    [InlineData("https://logaware.localhost")]
    [InlineData("http://host.docker.internal:18080")]
    [InlineData("https://simulador-logaware.interno")]
    [InlineData("https://logaware-simulator.interno")]
    public void LOGAWARE_apuntando_a_la_propia_maquina_o_a_un_simulador_se_rechaza(string baseUrl)
    {
        var problems = Problems(Config(Complete, With(LogawareOn, $"{Section}:BaseUrl", baseUrl)), AllSecrets);

        problems.Should().ContainSingle().Which.Should().Contain("BaseUrl").And.Contain("simulador");
    }

    [Fact]
    public void LOGAWARE_encendido_sin_URL_se_rechaza()
    {
        Problems(Config(Complete, With(LogawareOn, $"{Section}:BaseUrl", null)), AllSecrets)
            .Should().ContainSingle().Which.Should().Contain("Falta").And.Contain("BaseUrl");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void LOGAWARE_encendido_sin_LoginUrl_se_rechaza(string? loginUrl)
    {
        Problems(Config(Complete, With(LogawareOn, $"{Section}:LoginUrl", loginUrl)), AllSecrets)
            .Should().ContainSingle().Which.Should().Contain("Falta").And.Contain("LoginUrl");
    }

    [Theory]
    [InlineData("http://127.0.0.1:18080/lms-mobile/api/LoginWebAPI")]
    [InlineData("http://localhost:18080/lms-mobile/api/LoginWebAPI")]
    [InlineData("http://host.docker.internal:18080/lms-mobile/api/LoginWebAPI")]
    [InlineData("https://simulador-logaware.interno/lms-mobile/api/LoginWebAPI")]
    public void LoginUrl_apuntando_a_la_propia_maquina_o_a_un_simulador_se_rechaza(string loginUrl)
    {
        Problems(Config(Complete, With(LogawareOn, $"{Section}:LoginUrl", loginUrl)), AllSecrets)
            .Should().ContainSingle().Which.Should().Contain("LoginUrl").And.Contain("simulador");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("UNITST")]
    public void Sin_CompanyCodeRef_o_con_el_valor_en_claro_se_rechaza(string? reference)
    {
        Problems(Config(Complete, With(LogawareOn, $"{Section}:Credentials:CompanyCodeRef", reference)), AllSecrets)
            .Should().ContainSingle().Which.Should().Contain("Credentials:CompanyCodeRef").And.Contain("referencia").And.NotContain("UNITST");
    }

    [Fact]
    public void Credenciales_de_LOGAWARE_que_no_resuelven_se_rechazan_sin_mostrar_valores()
    {
        var problems = Problems(Config(Complete, LogawareOn), NoSecrets);

        problems.Should().HaveCount(3, "usuario, clave y código de compañía");
        problems.Should().OnlyContain(problem => problem.Contains("no resuelve", StringComparison.Ordinal));
    }

    [Fact]
    public void Una_credencial_de_LOGAWARE_escrita_como_valor_y_no_como_referencia_se_rechaza()
    {
        var problems = Problems(Config(Complete, With(LogawareOn, $"{Section}:Credentials:PasswordRef", "claveEnClaro")), AllSecrets);

        problems.Should().ContainSingle().Which.Should().Contain("referencia").And.NotContain("claveEnClaro");
    }

    [Fact]
    public void Con_LOGAWARE_apagado_su_URL_y_credenciales_no_se_miran()
    {
        var off = new Dictionary<string, string?> { [$"{Section}:BaseUrl"] = "http://127.0.0.1:18080" };

        Problems(Config(Complete, off), NoSecrets).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Development", false)]
    [InlineData("Uat", true)]
    [InlineData("uat", true)]
    [InlineData("Production", true)]
    [InlineData("Staging", false)]
    public void Solo_Uat_y_Production_son_ambientes_gestionados(string name, bool managed)
    {
        ManagedEnvironment.IsManaged(new FakeEnvironment(name)).Should().Be(managed);
    }

    [Fact]
    public void El_bloque_en_Development_no_exige_nada()
    {
        var run = () => new ManagedEnvironmentBootstrapper(new ServiceCollection(), Config(), new FakeEnvironment("Development")).Run();

        run.Should().NotThrow();
    }

    [Theory]
    [InlineData("Uat")]
    [InlineData("Production")]
    public void El_bloque_en_ambiente_gestionado_falla_con_las_claves_y_sin_valores(string environment)
    {
        var run = () => new ManagedEnvironmentBootstrapper(new ServiceCollection(), Config(), new FakeEnvironment(environment)).Run();

        run.Should().Throw<InvalidOperationException>().WithMessage($"*ASPNETCORE_ENVIRONMENT={environment}*ConnectionStrings:Xms*BootstrapServers*");
    }

    [Theory]
    [InlineData("Uat")]
    [InlineData("Production")]
    public void El_host_real_no_arranca_sin_la_base_y_arranca_con_todo_inyectado(string environment)
    {
        using var broken = new ProductionHost(ProductionHost.PublicHost, new Dictionary<string, string> { ["ConnectionStrings:Xms"] = string.Empty }, environment);
        var start = () => { _ = broken.Server; };
        start.Should().Throw<StartupFailureException>().WithMessage($"*ASPNETCORE_ENVIRONMENT={environment}*ConnectionStrings:Xms*");

        using var healthy = new ProductionHost(ProductionHost.PublicHost, environment: environment);
        var ok = () => { _ = healthy.Server; };
        ok.Should().NotThrow();
    }

    [Fact]
    public void El_host_real_de_Production_con_LOGAWARE_en_el_simulador_no_arranca()
    {
        var extra = new Dictionary<string, string>
        {
            [$"{Section}:Enabled"] = "true",
            [$"{Section}:BaseUrl"] = "http://127.0.0.1:18080",
        };
        using var host = new ProductionHost(ProductionHost.PublicHost, extra);

        var start = () => { _ = host.Server; };

        start.Should().Throw<StartupFailureException>().WithMessage("*BaseUrl*simulador*");
    }

    [Theory]
    [InlineData("Uat")]
    [InlineData("Production")]
    public void El_host_real_de_Uat_y_Production_con_LoginUrl_local_no_arranca(string environment)
    {
        var extra = new Dictionary<string, string>
        {
            [$"{Section}:Enabled"] = "true",
            [$"{Section}:BaseUrl"] = "https://api.logaware.example/test-api",
            [$"{Section}:LoginUrl"] = "http://127.0.0.1:18080/lms-mobile/api/LoginWebAPI",
        };
        using var host = new ProductionHost(ProductionHost.PublicHost, extra, environment);

        var start = () => { _ = host.Server; };

        start.Should().Throw<StartupFailureException>().WithMessage($"*ASPNETCORE_ENVIRONMENT={environment}*LoginUrl*simulador*");
    }

    [Theory]
    [InlineData("Uat")]
    [InlineData("Production")]
    public void El_host_real_de_Uat_y_Production_no_arranca_con_Kafka_Plaintext(string environment)
    {
        var plaintext = new Dictionary<string, string> { ["Messaging:Kafka:SecurityProtocol"] = "Plaintext", ["Messaging:Kafka:AllowPlaintext"] = "true" };
        using var host = new ProductionHost(ProductionHost.PublicHost, plaintext, environment);

        var start = () => { _ = host.Server; };

        start.Should().Throw<StartupFailureException>().WithMessage($"*ASPNETCORE_ENVIRONMENT={environment}*Messaging:Kafka:SecurityProtocol*Plaintext*");
    }

    [Fact]
    public void El_host_real_de_Development_arranca_con_Kafka_Plaintext()
    {
        var plaintext = new Dictionary<string, string> { ["Messaging:Kafka:SecurityProtocol"] = "Plaintext", ["Messaging:Kafka:AllowPlaintext"] = "true" };
        using var host = new ProductionHost("*", plaintext, environment: "Development");

        var start = () => { _ = host.Server; };

        start.Should().NotThrow();
    }

    [Fact]
    public void El_host_real_de_Development_arranca_sin_secretos()
    {
        var empty = new Dictionary<string, string> { ["ConnectionStrings:Xms"] = string.Empty, ["Messaging:Kafka:BootstrapServers"] = string.Empty };
        using var host = new ProductionHost("*", empty, environment: "Development");

        var start = () => { _ = host.Server; };

        start.Should().NotThrow();
    }

    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "Unimar.Xms.Presentation";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
