using System.Net;
using FluentAssertions;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>
/// PRO-01 (<c>LGW-PRO-01</c>) con el contrato real: <c>GET /api/Supplier/Supplier-01</c> sin cuerpo lista todos los proveedores y
/// XMS filtra por <c>identificador</c>. Caché diaria solo de los que existen; un rechazo de la consulta es error de protocolo y otro
/// error, indisponibilidad.
/// </summary>
public sealed class CarrierDirectoryTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private const string Carrier = "20601258481";

    private static LogawareCarrierDirectory Directory(StubHandler handler, TimeProvider? time = null, Action<LogawareOptions>? change = null)
    {
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid/test-api", change), time);
        var transport = new LogawareTransport(new HttpClient(handler), TimeSpan.FromSeconds(5));
        var sessions = Kit.Sessions(transport, runtime);
        return new LogawareCarrierDirectory(new LogawareApiClient(transport, sessions, runtime), runtime);
    }

    private static StubHandler Suppliers(params string[] documents) =>
        StubHandler.Json(HttpStatusCode.OK, Kit.Envelope(documents.Select(d => new { numero = "2026000001", nombre = "N TRANS S.A.C.", erpCodigo = d, identificador = d, propiedad = "T", tipo = "C" })));

    [Fact]
    public async Task Un_transportista_conocido_existe_y_se_cachea_el_resto_del_dia()
    {
        var (simulator, connection) = await Kit.StartAsync();
        await using var _ = simulator;
        var session = await connection.Session.AcquireAsync(Cancel);

        (await connection.Carriers.ExistsAsync("20512345671", session, Cancel)).Should().BeTrue();
        simulator.State.Arrivals.Should().Contain(a => a.Path == LogawareSimulatorApp.CarrierPath, "la consulta va a la ruta de PRO-01");
        await simulator.DisposeAsync();
        (await connection.Carriers.ExistsAsync("20512345671", session, Cancel)).Should().BeTrue("la caché diaria evita la segunda llamada (el simulador ya está apagado)");
    }

    [Fact]
    public async Task PRO_01_va_por_GET_sin_cuerpo_y_filtra_por_identificador()
    {
        var handler = Suppliers("20609452693", Carrier);
        var directory = Directory(handler);
        var session = new ProviderSession("tok");

        (await directory.ExistsAsync(Carrier, session, Cancel)).Should().BeTrue();
        (await directory.ExistsAsync("20600000005", session, Cancel)).Should().BeFalse();

        handler.Methods.Should().HaveCount(2).And.OnlyContain(m => m == HttpMethod.Get);
        handler.Uris.Should().OnlyContain(u => u == new Uri("http://stub.invalid/test-api/api/Supplier/Supplier-01"));
        handler.HadContent.Should().OnlyContain(had => !had, "PRO-01 no lleva cuerpo: lista a todos");
    }

    [Fact]
    public async Task La_cache_vence_con_su_vigencia_propia()
    {
        var time = new ManualTimeProvider(Kit.T0);
        var handler = Suppliers(Carrier);
        var directory = Directory(handler, time, o => o.CarrierCacheTtl = TimeSpan.FromHours(2));
        var session = new ProviderSession("tok");

        await directory.ExistsAsync(Carrier, session, Cancel);
        await directory.ExistsAsync(Carrier, session, Cancel);
        handler.Calls.Should().Be(1);
        time.Advance(TimeSpan.FromHours(3));
        await directory.ExistsAsync(Carrier, session, Cancel);

        handler.Calls.Should().Be(2);
    }

    [Fact]
    public async Task Un_transportista_desconocido_no_existe_y_no_se_cachea()
    {
        var (simulator, connection) = await Kit.StartAsync();
        await using var _ = simulator;
        var session = await connection.Session.AcquireAsync(Cancel);

        (await connection.Carriers.ExistsAsync("20600000005", session, Cancel)).Should().BeFalse();
        (await connection.Carriers.ExistsAsync("20600000005", session, Cancel)).Should().BeFalse();

        simulator.State.Arrivals.Count(a => a.Path == LogawareSimulatorApp.CarrierPath).Should().Be(2, "lo que no existe no se cachea: un alta posterior debe verse enseguida");
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"errors":["Parámetros de consulta inválidos."],"isSuccess":false}""")]
    [InlineData(HttpStatusCode.BadRequest, """{"errors":["Solicitud inválida."],"isSuccess":false}""")]
    public async Task Un_rechazo_de_negocio_de_PRO_01_es_error_de_protocolo_y_no_que_el_transportista_no_exista(HttpStatusCode status, string body)
    {
        var act = () => Directory(StubHandler.Json(status, body)).ExistsAsync(Carrier, new ProviderSession("tok"), Cancel);

        await act.Should().ThrowAsync<LogawareProtocolException>().WithMessage("*LGW-PRO-01*el transportista*");
    }

    [Fact]
    public async Task Un_404_de_PRO_01_es_indisponibilidad_y_no_que_el_transportista_no_exista()
    {
        var act = () => Directory(StubHandler.Json(HttpStatusCode.NotFound, string.Empty)).ExistsAsync(Carrier, new ProviderSession("tok"), Cancel);

        await act.Should().ThrowAsync<LogawareUnavailableException>().WithMessage("*LGW-PRO-01*HTTP 404*");
    }

    [Fact]
    public async Task Un_fallo_tecnico_de_PRO_01_es_indisponibilidad_sin_el_documento_en_el_mensaje()
    {
        var act = () => Directory(StubHandler.Json(HttpStatusCode.InternalServerError, string.Empty)).ExistsAsync(Carrier, new ProviderSession("tok"), Cancel);

        (await act.Should().ThrowAsync<LogawareUnavailableException>().WithMessage("*LGW-PRO-01*transportista*HTTP 500*"))
            .Which.Message.Should().NotContain(Carrier, "S-34");
    }

    [Fact]
    public async Task Un_documento_vacio_se_rechaza()
    {
        var (simulator, connection) = await Kit.StartAsync();
        await using var _ = simulator;

        var act = () => connection.Carriers.ExistsAsync(" ", ProviderSession.None, Cancel);

        await act.Should().ThrowAsync<ArgumentException>();
    }
}
