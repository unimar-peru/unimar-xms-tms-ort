using System.Net;
using FluentAssertions;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>
/// PRO-01 (<c>LGW-PRO-01</c>), la consulta de proveedores de LOGAWARE: el transportista mapeado debe existir antes de enviar la
/// orden. Mismo patrón que CLI-01: caché diaria solo de los que existen, 404 o rechazo = no existe, otro error = indisponibilidad.
/// </summary>
public sealed class CarrierDirectoryTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private static LogawareCarrierDirectory Directory(LogawareRuntime runtime, HttpClient http)
    {
        var transport = new LogawareTransport(http, TimeSpan.FromSeconds(5));
        var sessions = Kit.Sessions(transport, runtime);
        return new LogawareCarrierDirectory(new LogawareApiClient(transport, sessions, runtime), runtime);
    }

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
    public async Task La_cache_vence_con_su_vigencia_propia()
    {
        var time = new ManualTimeProvider(Kit.T0);
        var handler = StubHandler.Json(HttpStatusCode.OK, """{"resultado":true}""");
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid", o => o.CarrierCacheTtl = TimeSpan.FromHours(2)), time);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://stub.invalid") };
        var directory = Directory(runtime, http);
        var session = new ProviderSession("tok");

        await directory.ExistsAsync("20512345671", session, Cancel);
        await directory.ExistsAsync("20512345671", session, Cancel);
        handler.Calls.Should().Be(1);
        time.Advance(TimeSpan.FromHours(3));
        await directory.ExistsAsync("20512345671", session, Cancel);

        handler.Calls.Should().Be(2);
        handler.Bodies.Should().AllBe("""{"numeroIdentificacion":"20512345671"}""", "el formato de la consulta es propuesta (B-02)");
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

    [Fact]
    public async Task Un_rechazo_de_negocio_de_PRO_01_significa_que_el_transportista_no_existe()
    {
        var handler = StubHandler.Json(HttpStatusCode.OK, """{"resultado":false,"errores":["El proveedor no existe"]}""");
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid"));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://stub.invalid") };

        (await Directory(runtime, http).ExistsAsync("20512345671", new ProviderSession("tok"), Cancel)).Should().BeFalse();
    }

    [Fact]
    public async Task Un_404_de_PRO_01_significa_que_el_transportista_no_existe()
    {
        var handler = StubHandler.Json(HttpStatusCode.NotFound, string.Empty);
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid"));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://stub.invalid") };

        (await Directory(runtime, http).ExistsAsync("20512345671", new ProviderSession("tok"), Cancel)).Should().BeFalse();
    }

    [Fact]
    public async Task Un_fallo_tecnico_de_PRO_01_es_indisponibilidad_sin_el_documento_en_el_mensaje()
    {
        var (simulator, connection) = await Kit.StartAsync();
        await using var _ = simulator;
        var session = await connection.Session.AcquireAsync(Cancel);

        var act = () => connection.Carriers.ExistsAsync(LogawareSimulatorApp.FailingDocument, session, Cancel);

        (await act.Should().ThrowAsync<LogawareUnavailableException>().WithMessage("*LGW-PRO-01*transportista*HTTP 500*"))
            .Which.Message.Should().NotContain(LogawareSimulatorApp.FailingDocument, "S-34");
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
