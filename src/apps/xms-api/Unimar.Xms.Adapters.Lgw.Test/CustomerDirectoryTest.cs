using System.Net;
using FluentAssertions;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>
/// CLI-01 (<c>LGW-CLI-01</c>) con el contrato real: <c>GET /api/Client/Client-01</c> con <c>{"identificador": RUC}</c> en el cuerpo;
/// existe solo si algún elemento de <c>data</c> tiene ese identificador. Caché diaria de los que existen (R-09).
/// </summary>
public sealed class CustomerDirectoryTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private const string Ruc = "20100412447";

    private static LogawareCustomerDirectory Directory(StubHandler handler, TimeProvider? time = null, Action<LogawareOptions>? change = null)
    {
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid/test-api", change), time);
        var transport = new LogawareTransport(new HttpClient(handler), TimeSpan.FromSeconds(5));
        var sessions = Kit.Sessions(transport, runtime);
        return new LogawareCustomerDirectory(new LogawareApiClient(transport, sessions, runtime), runtime);
    }

    private static StubHandler Clients(params object[] data) => StubHandler.Json(HttpStatusCode.OK, Kit.Envelope(data));

    [Fact]
    public async Task Un_RUC_conocido_existe_y_se_cachea_el_resto_del_dia()
    {
        var (simulator, connection) = await Kit.StartAsync();
        await using var _ = simulator;
        var session = await connection.Session.AcquireAsync(Cancel);

        (await connection.Customers.ExistsAsync(Ruc, session, Cancel)).Should().BeTrue();
        simulator.State.Arrivals.Should().Contain(a => a.Path == LogawareSimulatorApp.CustomerPath, "la consulta va a la ruta de CLI-01 bajo el prefijo de la API");
        await simulator.DisposeAsync();
        (await connection.Customers.ExistsAsync(Ruc, session, Cancel)).Should().BeTrue("la caché diaria evita la segunda llamada (el simulador ya está apagado)");
    }

    [Fact]
    public async Task CLI_01_va_por_GET_con_el_identificador_en_el_cuerpo_y_conserva_el_prefijo_de_la_URL_base()
    {
        var handler = Clients(new { identificador = Ruc });

        (await Directory(handler).ExistsAsync(Ruc, new ProviderSession("tok"), Cancel)).Should().BeTrue();

        handler.Methods.Should().Equal(HttpMethod.Get);
        handler.Uris.Should().Equal(new Uri("http://stub.invalid/test-api/api/Client/Client-01"));
        handler.Bodies.Should().Equal($$"""{"identificador":"{{Ruc}}"}""");
        handler.Authorizations.Should().Equal("Bearer tok");
    }

    [Fact]
    public async Task La_cache_vence_con_su_vigencia()
    {
        var time = new ManualTimeProvider(Kit.T0);
        var handler = Clients(new { identificador = Ruc });
        var directory = Directory(handler, time, o => o.CustomerCacheTtl = TimeSpan.FromHours(24));
        var session = new ProviderSession("tok");

        await directory.ExistsAsync(Ruc, session, Cancel);
        await directory.ExistsAsync(Ruc, session, Cancel);
        handler.Calls.Should().Be(1);
        time.Advance(TimeSpan.FromHours(25));
        await directory.ExistsAsync(Ruc, session, Cancel);

        handler.Calls.Should().Be(2);
    }

    [Fact]
    public async Task Un_RUC_desconocido_no_existe_y_no_se_cachea()
    {
        var (simulator, connection) = await Kit.StartAsync();
        await using var _ = simulator;
        var session = await connection.Session.AcquireAsync(Cancel);

        (await connection.Customers.ExistsAsync("20999999991", session, Cancel)).Should().BeFalse();
        (await connection.Customers.ExistsAsync("20999999991", session, Cancel)).Should().BeFalse();

        simulator.State.Arrivals.Count(a => a.Path == LogawareSimulatorApp.CustomerPath).Should().Be(2, "lo que no existe no se cachea");
        simulator.State.Logins.Should().Be(1);
    }

    [Fact]
    public async Task CLI_01_con_data_vacia_significa_que_el_cliente_no_existe()
    {
        var handler = Clients();

        (await Directory(handler).ExistsAsync(Ruc, new ProviderSession("tok"), Cancel)).Should().BeFalse();
    }

    [Theory]
    [InlineData("""{"errors":[],"data":[{"identificador":"20100412447"}],"isSuccess":true}""", true)]
    [InlineData("""{"errors":[],"data":{"identificador":"20100412447","nombre":"X"},"isSuccess":true}""", true)]
    [InlineData("""{"errors":[],"data":[{"identificador":" 20100412447 "}],"isSuccess":true}""", true)]
    [InlineData("""{"errors":[],"data":null,"isSuccess":true}""", false)]
    [InlineData("""{"errors":[],"isSuccess":true}""", false)]
    [InlineData("""{"errors":[],"data":[{"erpCodigo":"20100412447"}],"isSuccess":true}""", false)]
    [InlineData("""{"errors":[],"data":["20100412447"],"isSuccess":true}""", false)]
    public async Task CLI_01_tolera_data_como_objeto_o_lista(string body, bool expected)
    {
        var handler = StubHandler.Json(HttpStatusCode.OK, body);

        (await Directory(handler).ExistsAsync(Ruc, new ProviderSession("tok"), Cancel)).Should().Be(expected);
    }

    [Fact]
    public async Task CLI_01_no_da_por_existente_un_elemento_con_otro_identificador()
    {
        var handler = Clients(new { identificador = "20104420282", erpCodigo = Ruc });

        (await Directory(handler).ExistsAsync(Ruc, new ProviderSession("tok"), Cancel)).Should().BeFalse(
            "si LOGAWARE ignorara el filtro y listara a todos, un RUC ajeno no debe pasar por existente");
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"errors":["El identificador no es válido."],"isSuccess":false}""")]
    [InlineData(HttpStatusCode.OK, """{"errors":["El identificador no es válido."],"isSuccess":false}""")]
    public async Task Un_rechazo_de_negocio_de_CLI_01_es_error_de_protocolo_y_no_que_el_cliente_no_exista(HttpStatusCode status, string body)
    {
        var act = () => Directory(StubHandler.Json(status, body)).ExistsAsync(Ruc, new ProviderSession("tok"), Cancel);

        (await act.Should().ThrowAsync<LogawareProtocolException>().WithMessage("*LGW-CLI-01*el cliente*"))
            .Which.Message.Should().NotContain(Ruc, "S-34");
    }

    [Fact]
    public async Task Un_fallo_tecnico_de_CLI_01_es_indisponibilidad_y_no_una_respuesta_de_no_existe()
    {
        var (simulator, connection) = await Kit.StartAsync();
        await using var _ = simulator;
        var session = await connection.Session.AcquireAsync(Cancel);

        var act = () => connection.Customers.ExistsAsync("20555555555", session, Cancel);

        await act.Should().ThrowAsync<LogawareUnavailableException>().WithMessage("*LGW-CLI-01*HTTP 500*");
    }

    [Fact]
    public async Task Un_404_de_CLI_01_es_indisponibilidad_y_no_que_el_cliente_no_exista()
    {
        var act = () => Directory(StubHandler.Json(HttpStatusCode.NotFound, string.Empty)).ExistsAsync(Ruc, new ProviderSession("tok"), Cancel);

        await act.Should().ThrowAsync<LogawareUnavailableException>().WithMessage("*LGW-CLI-01*HTTP 404*", "con el contrato real «no existe» es data vacía; un 404 es una ruta mal configurada");
    }

    [Fact]
    public async Task Un_RUC_vacio_se_rechaza()
    {
        var (simulator, connection) = await Kit.StartAsync();
        await using var _ = simulator;

        var act = () => connection.Customers.ExistsAsync(" ", ProviderSession.None, Cancel);

        await act.Should().ThrowAsync<ArgumentException>();
    }
}
