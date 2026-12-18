using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Unimar.Shells.Net.Sessions;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>El transporte HTTP resiliente y el inicio de sesión LO-01 (<c>LGW-LO-01</c>): plazos, errores de red, credenciales por referencia y enfriamiento.</summary>
public sealed class TransportAndAuthTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private static readonly Uri Target = new("http://stub.invalid/test-api/x");
    private static readonly LogawareCall Call = new(LogawareCalls.Customer, Kit.Adapter, HttpMethod.Get, Target);

    private static LogawareTransport Transport(HttpMessageHandler handler, TimeSpan? timeout = null) =>
        new(new HttpClient(handler), timeout ?? TimeSpan.FromSeconds(5));

    [Fact]
    public async Task Una_llamada_lleva_su_metodo_su_URL_absoluta_el_cuerpo_JSON_y_el_token_en_la_cabecera_Bearer()
    {
        var handler = StubHandler.Json(HttpStatusCode.OK, """{"ok":1}""");
        var post = Call with { Method = HttpMethod.Post };

        var reply = await Transport(handler).SendAsync(post, new LogawareRequest("""{"a":1}""", "tok-123"), Cancel);

        reply.Status.Should().Be(200);
        reply.IsSuccess.Should().BeTrue();
        handler.Methods.Should().Equal(HttpMethod.Post);
        handler.Uris.Should().Equal(Target);
        handler.Bodies.Should().Equal("""{"a":1}""");
        handler.Authorizations.Should().Equal("Bearer tok-123");
    }

    [Fact]
    public async Task Un_GET_lleva_cuerpo_JSON_si_lo_hay_y_ninguno_si_es_nulo()
    {
        var handler = StubHandler.Json(HttpStatusCode.OK, "{}");
        var transport = Transport(handler);

        await transport.SendAsync(Call, new LogawareRequest("""{"identificador":"20100412447"}""", "tok"), Cancel);
        await transport.SendAsync(Call, new LogawareRequest(null, "tok"), Cancel);

        handler.Methods.Should().Equal(HttpMethod.Get, HttpMethod.Get);
        handler.Bodies.Should().Equal("""{"identificador":"20100412447"}""", string.Empty);
        handler.HadContent.Should().Equal(true, false);
    }

    [Fact]
    public void Una_llamada_con_URL_relativa_o_sin_metodo_se_rechaza_al_construirla()
    {
        FluentActions.Invoking(() => new LogawareCall(LogawareCalls.Customer, Kit.Adapter, HttpMethod.Get, new Uri("/api/x", UriKind.Relative)))
            .Should().Throw<ArgumentException>().WithMessage("*absoluta*");
        FluentActions.Invoking(() => new LogawareCall(LogawareCalls.Customer, Kit.Adapter, null!, Target)).Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public async Task Sin_token_no_hay_cabecera_de_autorizacion()
    {
        var handler = StubHandler.Json(HttpStatusCode.OK, "{}");

        await Transport(handler).SendAsync(Call, new LogawareRequest("{}"), Cancel);

        handler.Authorizations.Should().Equal((string?)null);
    }

    [Fact]
    public async Task Un_corte_de_red_es_indisponibilidad_sin_datos_sensibles_en_el_mensaje()
    {
        var handler = new StubHandler((_, _) => throw new HttpRequestException("connection refused: tok-secreto"));

        var act = () => Transport(handler).SendAsync(Call, new LogawareRequest("{}", "tok-secreto"), Cancel);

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

        var act = () => Transport(handler, TimeSpan.FromMilliseconds(100)).SendAsync(Call, new LogawareRequest("{}"), Cancel);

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

        var act = () => Transport(handler).SendAsync(Call, new LogawareRequest("{}"), cts.Token);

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

        await Transport(StubHandler.Json(HttpStatusCode.OK, "{}")).SendAsync(Call, new LogawareRequest("{}"), Cancel);

        var activity = activities.Should().ContainSingle(a => a.OperationName == "xms.provider.call").Subject;
        activity.GetTagItem("unimar.adapter.code").Should().Be("LGW-CLI-01");
        activity.GetTagItem("unimar.adapter.family").Should().Be("LGW-CLI");
        activity.GetTagItem("unimar.adapter.system").Should().Be("LGW");
        activity.GetTagItem("xms.call.parent").Should().Be("LGW-ORT-06");
        activity.GetTagItem("xms.call.outcome").Should().Be("2xx");
        activity.GetTagItem("http.request.method").Should().Be("GET");
    }

    [Fact]
    public async Task El_login_va_por_PUT_a_su_URL_absoluta_y_no_a_la_URL_base()
    {
        var handler = StubHandler.Json(HttpStatusCode.OK, Kit.LoginOk("abc"));
        var runtime = Kit.Runtime(Kit.Options("https://unimar.example.com/test-api"));

        await Kit.Authenticator(Transport(handler), runtime).IssueAsync(Cancel);

        handler.Methods.Should().Equal(HttpMethod.Put);
        handler.Uris.Should().Equal(new Uri(Kit.RemoteLoginUrl));
    }

    [Fact]
    public async Task LO_01_resuelve_las_credenciales_de_sus_referencias_y_las_envia_con_los_nombres_reales()
    {
        var handler = StubHandler.Json(HttpStatusCode.OK, Kit.LoginOk("abc"));
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid"));

        var issued = await Kit.Authenticator(Transport(handler), runtime).IssueAsync(Cancel);

        issued.Value.Should().Be("abc");
        issued.ExpiresAt.Should().BeNull("un token que no es JWT no trae exp: la shell renueva a los RenewAfter");
        var body = JsonDocument.Parse(handler.Bodies.Single()).RootElement;
        body.EnumerateObject().Select(p => p.Name).Should().Equal("UserName", "Password", "CompanyCode");
        body.GetProperty("UserName").GetString().Should().Be("simulador");
        body.GetProperty("Password").GetString().Should().Be("simulador");
        body.GetProperty("CompanyCode").GetString().Should().Be("UNITST");
        handler.Authorizations.Should().Equal((string?)null);
    }

    [Fact]
    public async Task La_vigencia_del_token_sale_del_exp_del_JWT()
    {
        var time = new ManualTimeProvider(Kit.T0);
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid"), time);
        var exp = Kit.T0.AddMinutes(30);
        var token = Kit.Jwt(new { name = "B2BWebAPI", exp = exp.ToUnixTimeSeconds() });

        var issued = await Kit.Authenticator(Transport(StubHandler.Json(HttpStatusCode.OK, Kit.LoginOk(token))), runtime).IssueAsync(Cancel);

        issued.Value.Should().Be(token);
        issued.ExpiresAt.Should().Be(exp);
    }

    [Theory]
    [InlineData("sin-puntos")]
    [InlineData("a.%%%.c")]
    [InlineData("a.e30.c")]
    [InlineData("a.eyJleHAiOiJ4In0.c")]
    public void Un_exp_ilegible_deja_la_renovacion_a_RenewAfter(string token)
    {
        LogawareAuthenticator.ExpiresAt(token, Kit.T0).Should().BeNull();
    }

    [Fact]
    public void Un_exp_ya_vencido_deja_la_renovacion_a_RenewAfter()
    {
        LogawareAuthenticator.ExpiresAt(Kit.Jwt(new { exp = Kit.T0.AddMinutes(-1).ToUnixTimeSeconds() }), Kit.T0).Should().BeNull();
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, """{"Errors":["Credenciales"]}""")]
    [InlineData(HttpStatusCode.BadRequest, "")]
    [InlineData(HttpStatusCode.OK, """{"Errors":["Usuario incorrecto"],"Token":null,"Successful":false}""")]
    [InlineData(HttpStatusCode.OK, """{"sin":"token"}""")]
    [InlineData(HttpStatusCode.OK, """{"Successful":true,"Token":""}""")]
    [InlineData(HttpStatusCode.OK, """{"Successful":true}""")]
    [InlineData(HttpStatusCode.OK, """no es json""")]
    [InlineData(HttpStatusCode.OK, """[1]""")]
    [InlineData(HttpStatusCode.InternalServerError, "")]
    public async Task Un_inicio_de_sesion_rechazado_o_sin_token_es_fallo_de_infraestructura_sin_credenciales_en_el_mensaje(HttpStatusCode status, string body)
    {
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid"));

        var act = () => Kit.Authenticator(Transport(StubHandler.Json(status, body)), runtime).IssueAsync(Cancel);

        var error = (await act.Should().ThrowAsync<LogawareUnavailableException>()).Which;
        error.Message.Should().Contain("LGW-LO-01").And.NotContain("simulador").And.NotContain("UNITST");
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"Errors":["Usuario incorrecto"],"Token":null,"Successful":false}""")]
    [InlineData(HttpStatusCode.OK, """{"Errors":[],"Token":"abc"}""")]
    [InlineData(HttpStatusCode.BadRequest, "")]
    [InlineData(HttpStatusCode.Unauthorized, "")]
    [InlineData(HttpStatusCode.Forbidden, "")]
    public async Task Un_login_con_Successful_falso_es_rechazo_y_suspende_los_inicios_durante_el_enfriamiento(HttpStatusCode status, string body)
    {
        var time = new ManualTimeProvider(Kit.T0);
        var log = new ListLogger();
        var handler = StubHandler.Json(status, body);
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid", o => o.Session.RejectedLoginCooldown = TimeSpan.FromMinutes(15)), time) with { Logger = log };
        var authenticator = Kit.Authenticator(Transport(handler), runtime);

        var first = () => authenticator.IssueAsync(Cancel);
        (await first.Should().ThrowAsync<LogawareUnavailableException>()).Which.Message.Should().Contain("no se reintenta");
        time.Advance(TimeSpan.FromMinutes(14));
        var during = () => authenticator.IssueAsync(Cancel);
        await during.Should().ThrowAsync<LogawareUnavailableException>().WithMessage("*rechazó las credenciales*");

        handler.Calls.Should().Be(1, "durante el enfriamiento no sale ningún inicio de sesión: la cuenta de LOGAWARE se bloquea por intentos");
        log.Entries.Should().ContainSingle(e => e.Level == LogLevel.Error)
            .Which.Message.Should().Contain("LGW-ORT-06").And.NotContain("simulador").And.NotContain("UNITST").And.NotContain("Usuario incorrecto");

        time.Advance(TimeSpan.FromMinutes(2));
        await authenticator.Invoking(a => a.IssueAsync(Cancel)).Should().ThrowAsync<LogawareUnavailableException>();
        handler.Calls.Should().Be(2, "pasado el enfriamiento se vuelve a intentar una vez");
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Un_5xx_del_login_no_activa_el_enfriamiento(HttpStatusCode status)
    {
        var handler = StubHandler.Json(status, string.Empty);
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid"), new ManualTimeProvider(Kit.T0));
        var authenticator = Kit.Authenticator(Transport(handler), runtime);

        await authenticator.Invoking(a => a.IssueAsync(Cancel)).Should().ThrowAsync<LogawareUnavailableException>().WithMessage("*no atendió*");
        await authenticator.Invoking(a => a.IssueAsync(Cancel)).Should().ThrowAsync<LogawareUnavailableException>().WithMessage("*no atendió*");

        handler.Calls.Should().Be(2, "una caída de LOGAWARE no es un rechazo de credenciales: se reintenta");
    }

    [Fact]
    public async Task Un_plazo_agotado_del_login_no_activa_el_enfriamiento()
    {
        var calls = 0;
        var handler = new StubHandler(async (_, token) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                await Task.Delay(TimeSpan.FromSeconds(30), token);
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Kit.LoginOk("abc")) };
        });
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid"), new ManualTimeProvider(Kit.T0));
        var authenticator = Kit.Authenticator(Transport(handler, TimeSpan.FromMilliseconds(100)), runtime);

        await authenticator.Invoking(a => a.IssueAsync(Cancel)).Should().ThrowAsync<LogawareUnavailableException>().WithMessage("*plazo*");

        (await authenticator.IssueAsync(Cancel)).Value.Should().Be("abc");
    }

    [Fact]
    public async Task Una_URLService_distinta_de_la_URL_base_solo_se_avisa()
    {
        var log = new ListLogger();
        var runtime = Kit.Runtime(Kit.Options("https://unimar.example.com/test-api")) with { Logger = log };
        var transport = Transport(StubHandler.Json(HttpStatusCode.OK, Kit.LoginOk("abc", "https://otro.example.com/prod-api")));

        (await Kit.Authenticator(transport, runtime).IssueAsync(Cancel)).Value.Should().Be("abc");

        log.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning).Which.Message.Should().Contain("https://otro.example.com/prod-api");
    }

    [Fact]
    public async Task Una_URLService_igual_a_la_URL_base_no_avisa()
    {
        var log = new ListLogger();
        var runtime = Kit.Runtime(Kit.Options("https://unimar.example.com/test-api/")) with { Logger = log };
        var transport = Transport(StubHandler.Json(HttpStatusCode.OK, Kit.LoginOk("abc", "https://UNIMAR.example.com/test-api")));

        await Kit.Authenticator(transport, runtime).IssueAsync(Cancel);

        log.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task Una_referencia_de_credencial_que_no_resuelve_falla_al_iniciar_sesion_y_no_al_arrancar()
    {
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid", o => o.Credentials.UsernameRef = "env:NO_EXISTE"));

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

    private sealed record Entry(LogLevel Level, string Message);

    private sealed class ListLogger : ILogger
    {
        private readonly List<Entry> _entries = [];

        public IReadOnlyList<Entry> Entries
        {
            get
            {
                lock (_entries)
                {
                    return [.. _entries];
                }
            }
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_entries)
            {
                _entries.Add(new Entry(logLevel, formatter(state, exception)));
            }
        }
    }
}
