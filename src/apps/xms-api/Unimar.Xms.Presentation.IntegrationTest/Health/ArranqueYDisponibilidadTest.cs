using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Serilog.Events;
using Unimar.Xms.Presentation.IntegrationTest.Support;

namespace Unimar.Xms.Presentation.IntegrationTest.Health;

/// <summary>
/// H-02 y B-09 con el host real: sin Kafka y con adaptadores encendidos no arranca (salvo la bandera de desarrollo), y
/// <c>/health/ready</c> responde 503 con la dependencia que falla. Sin Docker: la base y el bróker son inalcanzables a propósito; el 200
/// con ambos reales lo cubre el E2E.
/// </summary>
public sealed class ArranqueYDisponibilidadTest
{
    private const string UnreachableDatabase = "Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true;Connect Timeout=2";

    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private sealed class Host(IReadOnlyDictionary<string, string> settings) : WebApplicationFactory<Program>
    {
        public CapturingSink Sink { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // UseSetting y no ConfigureAppConfiguration: Program lee la configuración al registrar los servicios, antes de Build().
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureServices(services => services.AddSingleton<ILogEventSink>(Sink));
        }
    }

    private static Dictionary<string, string> WithoutKafka(bool allowInert) => new()
    {
        ["ConnectionStrings:Xms"] = UnreachableDatabase,
        ["Xms:Adapters:ECO-TST-00:Enabled"] = "true",
        ["Xms:AllowInertConsumer"] = allowInert ? "true" : "false",
    };

    [Fact]
    public void Con_un_adaptador_encendido_y_sin_Kafka_el_host_no_arranca_y_lista_los_adaptadores()
    {
        using var host = new Host(WithoutKafka(allowInert: false));

        var start = () => { _ = host.Server; };

        start.Should().Throw<InvalidOperationException>()
            .WithMessage("*ECO-TST-00*Messaging:Kafka:BootstrapServers*Xms:AllowInertConsumer*");
    }

    [Fact]
    public void Con_la_bandera_de_desarrollo_el_host_arranca_inerte_y_lo_advierte_en_el_registro()
    {
        using var host = new Host(WithoutKafka(allowInert: true));

        _ = host.Server;

        host.Sink.Events.Should().ContainSingle(e => e.Level == LogEventLevel.Warning && e.RenderMessage().Contains("Xms:AllowInertConsumer=true")
            && e.RenderMessage().Contains("ECO-TST-00"));
    }

    [Fact]
    public async Task Con_la_base_y_Kafka_inalcanzables_ready_responde_503_con_los_nombres_y_la_vida_sigue_en_200()
    {
        using var host = new Host(new Dictionary<string, string>
        {
            ["ConnectionStrings:Xms"] = UnreachableDatabase,
            ["Messaging:Kafka:BootstrapServers"] = "localhost:1",
            ["Messaging:Kafka:SecurityProtocol"] = "Plaintext",
            ["Messaging:Kafka:AllowPlaintext"] = "true",
        });
        using var client = host.CreateClient();

        var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Cancel);
        var live = await client.GetAsync(new Uri("/health", UriKind.Relative), Cancel);

        ready.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        using var body = JsonDocument.Parse(await ready.Content.ReadAsStringAsync(Cancel));
        body.RootElement.GetProperty("status").GetString().Should().Be("unavailable");
        body.RootElement.GetProperty("failing").EnumerateArray().Select(e => e.GetString()).Should().BeEquivalentTo("sql", "kafka");
        (await ready.Content.ReadAsStringAsync(Cancel)).Should().NotContain("Password").And.NotContain("127.0.0.1");
        live.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
