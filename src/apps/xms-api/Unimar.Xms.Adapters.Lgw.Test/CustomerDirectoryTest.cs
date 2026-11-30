using System.Net;
using FluentAssertions;
using Unimar.Shells.Net.Sessions;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>CLI-01 (<c>LGW-CLI-01</c>): el RUC debe existir en LOGAWARE, con caché diaria de los que existen (R-09).</summary>
public sealed class CustomerDirectoryTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Un_RUC_conocido_existe_y_se_cachea_el_resto_del_dia()
    {
        var (simulator, connection) = await Kit.StartAsync();
        await using var _ = simulator;
        var session = await connection.Session.AcquireAsync(Cancel);

        (await connection.Customers.ExistsAsync("20100412447", session, Cancel)).Should().BeTrue();
        await simulator.DisposeAsync();
        (await connection.Customers.ExistsAsync("20100412447", session, Cancel)).Should().BeTrue("la caché diaria evita la segunda llamada (el simulador ya está apagado)");
    }

    [Fact]
    public async Task La_cache_vence_con_su_vigencia()
    {
        var time = new ManualTimeProvider(Kit.T0);
        var handler = StubHandler.Json(HttpStatusCode.OK, """{"resultado":true}""");
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid", o => o.CustomerCacheTtl = TimeSpan.FromHours(24)), time);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://stub.invalid") };
        var transport = new LogawareTransport(http, TimeSpan.FromSeconds(5));
        var sessions = Kit.Sessions(transport, runtime);
        var directory = new LogawareCustomerDirectory(new LogawareApiClient(transport, sessions, runtime), runtime);
        var session = new ProviderSession("tok");

        await directory.ExistsAsync("20100412447", session, Cancel);
        await directory.ExistsAsync("20100412447", session, Cancel);
        handler.Calls.Should().Be(1);
        time.Advance(TimeSpan.FromHours(25));
        await directory.ExistsAsync("20100412447", session, Cancel);

        handler.Calls.Should().Be(2);
    }

    [Fact]
    public async Task Un_RUC_desconocido_no_existe_y_no_se_cachea()
    {
        var (simulator, connection) = await Kit.StartAsync();
        await using var _ = simulator;
        var session = await connection.Session.AcquireAsync(Cancel);

        (await connection.Customers.ExistsAsync("20999999991", session, Cancel)).Should().BeFalse();

        simulator.State.Logins.Should().Be(1);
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
    public async Task Un_404_de_CLI_01_significa_que_el_cliente_no_existe()
    {
        var handler = StubHandler.Json(HttpStatusCode.NotFound, string.Empty);
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid"));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://stub.invalid") };
        var transport = new LogawareTransport(http, TimeSpan.FromSeconds(5));
        var sessions = Kit.Sessions(transport, runtime);
        var directory = new LogawareCustomerDirectory(new LogawareApiClient(transport, sessions, runtime), runtime);

        (await directory.ExistsAsync("20100412447", new ProviderSession("tok"), Cancel)).Should().BeFalse();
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
