using System.Diagnostics;
using System.Net;
using System.Net.Http;
using FluentAssertions;
using Unimar.Shells.Net.Sessions;
using Unimar.Xms.Application.Observability;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>El transporte HTTP resiliente y el inicio de sesión LO-01 (<c>LGW-LO-01</c>): plazos, errores de red y credenciales por referencia.</summary>
public sealed class TransportAndAuthTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private static readonly LogawareCall Call = new(LogawareCalls.Customer, Kit.Adapter, "/x");

    private static LogawareTransport Transport(HttpMessageHandler handler, TimeSpan? timeout = null) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://stub.invalid") }, timeout ?? TimeSpan.FromSeconds(5));

    [Fact]
    public async Task Un_POST_lleva_el_cuerpo_JSON_y_el_token_en_la_cabecera_Bearer()
    {
        var handler = StubHandler.Json(HttpStatusCode.OK, """{"ok":1}""");

        var reply = await Transport(handler).PostAsync(Call, new LogawareRequest("""{"a":1}""", "tok-123"), Cancel);

        reply.Status.Should().Be(200);
        reply.IsSuccess.Should().BeTrue();
        handler.Bodies.Should().Equal("""{"a":1}""");
        handler.Authorizations.Should().Equal("Bearer tok-123");
    }

    [Fact]
    public async Task Sin_token_no_hay_cabecera_de_autorizacion()
    {
        var handler = StubHandler.Json(HttpStatusCode.OK, "{}");

        await Transport(handler).PostAsync(Call, new LogawareRequest("{}"), Cancel);

        handler.Authorizations.Should().Equal((string?)null);
    }

    [Fact]
    public async Task Un_corte_de_red_es_indisponibilidad_sin_datos_sensibles_en_el_mensaje()
    {
        var handler = new StubHandler((_, _) => throw new HttpRequestException("connection refused: tok-secreto"));

        var act = () => Transport(handler).PostAsync(Call, new LogawareRequest("{}", "tok-secreto"), Cancel);

        var error = (await act.Should().ThrowAsync<LogawareUnavailableException>()).Which;
        error.Message.Should().Contain("LGW-CLI-01").And.NotContain("tok-secreto");
    }

    [Fact]
    public async Task Pasado_el_plazo_la_llamada_es_indisponibilidad()
    {
        var handler = new StubHandler(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), token);
            return new HttpResponseMessage();
        });

        var act = () => Transport(handler, TimeSpan.FromMilliseconds(100)).PostAsync(Call, new LogawareRequest("{}"), Cancel);

        (await act.Should().ThrowAsync<LogawareUnavailableException>()).Which.Message.Should().Contain("plazo");
    }

    [Fact]
    public async Task La_cancelacion_del_llamador_no_se_confunde_con_el_plazo()
    {
        var handler = new StubHandler(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), token);
            return new HttpResponseMessage();
        });
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var act = () => Transport(handler).PostAsync(Call, new LogawareRequest("{}"), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Cada_llamada_deja_una_actividad_con_el_codigo_de_la_llamada_interna_y_su_adaptador_padre()
    {
        // Otras pruebas, en paralelo, emiten al mismo ActivitySource: se filtra por la traza de esta prueba, no por la fuente.
        using var testSource = new ActivitySource("prueba.xms.lgw.transporte");
        var activities = new List<Activity>();
        var traceId = default(ActivityTraceId);
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == XmsTelemetry.SourceName || source == testSource,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = a =>
            {
                if (a.TraceId == traceId)
                {
                    lock (activities)
                    {
                        activities.Add(a);
                    }
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        using var root = testSource.StartActivity("prueba");
        traceId = root!.TraceId;

        await Transport(StubHandler.Json(HttpStatusCode.OK, "{}")).PostAsync(Call, new LogawareRequest("{}"), Cancel);

        var activity = activities.Should().ContainSingle(a => a.OperationName == "xms.provider.call").Subject;
        activity.GetTagItem("unimar.adapter.code").Should().Be("LGW-CLI-01");
        activity.GetTagItem("unimar.adapter.family").Should().Be("LGW-CLI");
        activity.GetTagItem("unimar.adapter.system").Should().Be("LGW");
        activity.GetTagItem("xms.call.parent").Should().Be("LGW-ORT-06");
        activity.GetTagItem("xms.call.outcome").Should().Be("2xx");
    }

    [Fact]
    public async Task LO_01_resuelve_las_credenciales_de_sus_referencias_y_devuelve_el_token()
    {
        var handler = StubHandler.Json(HttpStatusCode.OK, """{"token":"abc"}""");
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid"));

        var issued = await Kit.Authenticator(Transport(handler), runtime).IssueAsync(Cancel);

        issued.Value.Should().Be("abc");
        issued.ExpiresAt.Should().BeNull("LOGAWARE no ha dicho si informa la expiración");
        handler.Bodies.Single().Should().Contain("\"usuario\":\"simulador\"").And.Contain("\"clave\":\"simulador\"");
        handler.Authorizations.Should().Equal((string?)null);
    }

    [Fact]
    public async Task LO_01_usa_la_expiracion_si_LOGAWARE_la_informa()
    {
        var time = new Unimar.Xms.Simulators.Logaware.ManualTimeProvider(Kit.T0);
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid"), time);

        var issued = await Kit.Authenticator(Transport(StubHandler.Json(HttpStatusCode.OK, """{"token":"abc","expiraEn":1200}""")), runtime).IssueAsync(Cancel);

        issued.ExpiresAt.Should().Be(Kit.T0.AddSeconds(1200));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, """{"resultado":false}""")]
    [InlineData(HttpStatusCode.OK, """{"sin":"token"}""")]
    [InlineData(HttpStatusCode.OK, """no es json""")]
    [InlineData(HttpStatusCode.OK, """[1]""")]
    public async Task Un_inicio_de_sesion_rechazado_o_sin_token_es_fallo_de_infraestructura_sin_credenciales_en_el_mensaje(HttpStatusCode status, string body)
    {
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid"));

        var act = () => Kit.Authenticator(Transport(StubHandler.Json(status, body)), runtime).IssueAsync(Cancel);

        var error = (await act.Should().ThrowAsync<LogawareUnavailableException>()).Which;
        error.Message.Should().Contain("LGW-LO-01").And.NotContain("simulador");
    }

    [Fact]
    public async Task Una_referencia_de_credencial_que_no_resuelve_falla_al_iniciar_sesion_y_no_al_arrancar()
    {
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid", o => o.Credentials = new LogawareCredentials { UsernameRef = "env:NO_EXISTE", PasswordRef = "env:XMS_LGW_PASSWORD" }));

        var act = () => Kit.Authenticator(Transport(StubHandler.Json(HttpStatusCode.OK, "{}")), runtime).IssueAsync(Cancel);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*NO_EXISTE*no resuelve*");
    }

    [Fact]
    public async Task La_sesion_entrega_el_token_del_gestor()
    {
        var (simulator, connection) = await Kit.StartAsync();
        await using var _ = simulator;

        var session = await connection.Session.AcquireAsync(Cancel);

        session.Token.Should().NotBeNullOrEmpty();
        simulator.State.Logins.Should().Be(1);
    }
}
