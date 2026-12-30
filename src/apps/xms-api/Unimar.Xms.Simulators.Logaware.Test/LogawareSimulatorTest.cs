using System.Text;
using System.Text.Json;
using FluentAssertions;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Simulators.Logaware.Test;

/// <summary>
/// El simulador de LOGAWARE con el contrato real (Swagger de <c>/test-api</c> y prueba en vivo del 2026-12-18): LO-01 por <c>PUT</c> en la
/// raíz con token JWT de 30 minutos y bloqueo por intentos, CLI-01 y PRO-01 por <c>GET</c>, y ORT-06 con todos sus escenarios, bajo el
/// prefijo <c>/test-api</c> y con el sobre <c>{"errors", "data", "isSuccess"}</c>.
/// </summary>
public sealed class LogawareSimulatorTest : IAsyncLifetime
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);
    private readonly SimulatorOptions _options = new() { TimeoutDelay = TimeSpan.FromMilliseconds(300), LateDelay = TimeSpan.FromMilliseconds(120) };
    private readonly ManualTimeProvider _time = new(T0);
    private RunningSimulator _simulator = null!;
    private SimulatorClient _client = null!;

    public async ValueTask InitializeAsync()
    {
        _simulator = await RunningSimulator.StartAsync(_options, _time);
        _client = new SimulatorClient(_simulator, _options);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _simulator.DisposeAsync();
    }

    private HttpClient Control() => new() { BaseAddress = new Uri(_simulator.BaseUrl) };

    [Fact]
    public async Task El_simulador_sirve_las_APIs_bajo_test_api_y_el_login_en_la_raiz()
    {
        _simulator.ApiBaseUrl.Should().Be(_simulator.BaseUrl + "/test-api");
        _simulator.LoginUrl.Should().Be(_simulator.BaseUrl + "/lms-mobile/api/LoginWebAPI");
        var token = await _client.LoginAsync();
        using var http = Control();

        (await _client.OrderAsync(Orders.Valid("E-PFX"), token)).Status.Should().Be(200);
        using var withoutPrefix = new HttpRequestMessage(HttpMethod.Post, LogawareSimulatorApp.TransportOrderPath)
        {
            Content = new StringContent(Orders.Valid("E-PFX-2"), Encoding.UTF8, "application/json"),
        };
        withoutPrefix.Headers.Authorization = new("Bearer", token);
        (await http.SendAsync(withoutPrefix, TestContext.Current.CancellationToken)).StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound, "sin /test-api no hay API");
    }

    [Fact]
    public async Task LO_01_emite_un_token_JWT_con_exp_y_la_URL_de_servicio_con_credenciales_validas()
    {
        var reply = await _client.LoginAsync(JsonSerializer.Serialize(new { UserName = "simulador", Password = "simulador", CompanyCode = "UNITST" }));

        reply.Status.Should().Be(200);
        reply.Json.GetProperty("Successful").GetBoolean().Should().BeTrue();
        reply.Json.GetProperty("URLService").GetString().Should().Be(_simulator.ApiBaseUrl);
        var token = reply.Json.GetProperty("Token").GetString()!;
        var payload = JsonDocument.Parse(System.Buffers.Text.Base64Url.DecodeFromChars(token.Split('.')[1])).RootElement;
        DateTimeOffset.FromUnixTimeSeconds(payload.GetProperty("exp").GetInt64()).Should().Be(T0.AddMinutes(30), "el token de LOGAWARE dura 30 minutos");
        _simulator.State.Logins.Should().Be(1);
    }

    [Theory]
    [InlineData("""{"UserName":"simulador","Password":"simulador"}""")]
    [InlineData("""{"UserName":"simulador","Password":"simulador","CompanyCode":"OTRA"}""")]
    [InlineData("""{"UserName":"x","Password":"y","CompanyCode":"UNITST"}""")]
    [InlineData("""{"usuario":"simulador","clave":"simulador"}""")]
    public async Task El_login_del_simulador_exige_CompanyCode_y_responde_200_con_Successful_falso(string body)
    {
        var reply = await _client.LoginAsync(body);

        reply.Status.Should().Be(200, "SUPUESTO: LO-01 responde 200 también al rechazar");
        reply.Json.GetProperty("Successful").GetBoolean().Should().BeFalse();
        reply.Json.GetProperty("Token").ValueKind.Should().Be(JsonValueKind.Null);
        _simulator.State.Logins.Should().Be(0);
    }

    [Fact]
    public async Task Tras_tres_logins_fallidos_la_cuenta_se_bloquea_hasta_el_reset()
    {
        for (var i = 0; i < 3; i++)
        {
            await _client.LoginAsync("""{"UserName":"simulador","Password":"mala","CompanyCode":"UNITST"}""");
        }

        var locked = await _client.LoginAsync(JsonSerializer.Serialize(new { UserName = "simulador", Password = "simulador", CompanyCode = "UNITST" }));

        locked.Json.GetProperty("Successful").GetBoolean().Should().BeFalse("con la cuenta bloqueada ni las credenciales válidas entran");
        locked.Json.GetProperty("Errors")[0].GetString().Should().Be(LogawareSimulatorApp.LockedMessage);
        using var http = Control();
        (await http.PostAsync("/sim/reset", null, TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();
        (await _client.LoginAsync()).Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Un_login_correcto_pone_a_cero_los_fallidos()
    {
        await _client.LoginAsync("""{"UserName":"simulador","Password":"mala","CompanyCode":"UNITST"}""");
        await _client.LoginAsync("""{"UserName":"simulador","Password":"mala","CompanyCode":"UNITST"}""");
        await _client.LoginAsync();
        await _client.LoginAsync("""{"UserName":"simulador","Password":"mala","CompanyCode":"UNITST"}""");

        _simulator.State.FailedLogins.Should().Be(1);
        (await _client.LoginAsync()).Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task El_gancho_OnOrderReceived_se_invoca_con_el_erpCodigo_antes_de_responder()
    {
        var seen = new List<string>();
        var options = new SimulatorOptions { OnOrderReceived = (erp, _) => { seen.Add(erp); return Task.CompletedTask; } };
        await using var simulator = await RunningSimulator.StartAsync(options, _time);
        using var client = new SimulatorClient(simulator, options);
        var token = await client.LoginAsync();

        var reply = await client.OrderAsync(Orders.Valid("E-HOOK"), token);

        reply.Status.Should().Be(200);
        seen.Should().Equal("E-HOOK");
    }

    [Fact]
    public async Task El_token_vence_a_los_30_minutos_con_el_reloj_comprimido()
    {
        var token = await _client.LoginAsync();
        (await _client.OrderAsync(Orders.Valid("E-1"), token)).Status.Should().Be(200);

        _time.Advance(TimeSpan.FromMinutes(29));
        (await _client.OrderAsync(Orders.Valid("E-2"), token)).Status.Should().Be(200);
        _time.Advance(TimeSpan.FromMinutes(2));
        var expired = await _client.OrderAsync(Orders.Valid("E-3"), token);

        expired.Status.Should().Be(401);
        expired.Body.Should().BeEmpty("el 401 de LOGAWARE va sin cuerpo");
    }

    [Fact]
    public async Task Los_tokens_se_pueden_expirar_a_la_fuerza_y_sin_token_no_hay_acceso()
    {
        var token = await _client.LoginAsync();
        using var http = Control();
        (await http.PostAsync("/sim/expire-tokens", null, TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();

        (await _client.OrderAsync(Orders.Valid("E-1"), token)).Status.Should().Be(401);
        (await _client.OrderAsync(Orders.Valid("E-1"), null)).Status.Should().Be(401);
    }

    [Fact]
    public async Task El_token_en_el_cuerpo_no_autentica()
    {
        var token = await _client.LoginAsync();
        var withToken = Orders.Valid("E-1", o => o["token"] = token);

        (await _client.OrderAsync(withToken, null)).Status.Should().Be(401, "el Swagger declara solo el esquema Bearer");
    }

    [Fact]
    public async Task El_aviso_de_sesion_invalida_puede_ser_solo_texto()
    {
        _options.AuthFailure = AuthFailureStyle.TextOnly;

        var denied = await _client.OrderAsync(Orders.Valid("E-1"), "token-malo");

        denied.Status.Should().Be(200);
        denied.Json.GetProperty("isSuccess").GetBoolean().Should().BeFalse();
        denied.Errors.Should().ContainSingle().Which.Should().Contain("Token");
    }

    [Fact]
    public async Task La_aceptacion_trae_ortNumero_en_la_raiz_salvo_que_se_pida_sin_numero()
    {
        var token = await _client.LoginAsync();

        var real = await _client.OrderAsync(Orders.Valid("E-NUM-1"), token);
        _options.OrtNumberInReply = false;
        var withoutNumber = await _client.OrderAsync(Orders.Valid("E-NUM-2"), token);

        // La forma real de UNITST (2026-12-22): {"errors":[],"ortNumero":"2026120009","isSuccess":true}.
        real.Json.EnumerateObject().Select(p => p.Name).Should().Equal("errors", "ortNumero", "isSuccess");
        real.Json.GetProperty("ortNumero").GetString().Should().MatchRegex("^[0-9]{10}$").And.Be(_simulator.State.Find("E-NUM-1")!.Number);
        withoutNumber.Json.GetProperty("isSuccess").GetBoolean().Should().BeTrue();
        withoutNumber.Json.TryGetProperty("ortNumero", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Reenviar_el_mismo_erpCodigo_actualiza_y_no_crea_otra_orden()
    {
        var token = await _client.LoginAsync();

        var first = await _client.OrderAsync(Orders.Valid("E-9"), token);
        var second = await _client.OrderAsync(Orders.Valid("E-9"), token);
        var other = await _client.OrderAsync(Orders.Valid("E-10"), token);

        static string Number(SimulatorClient.Reply reply) => reply.Json.GetProperty("ortNumero").GetString()!;
        Number(first).Should().Be(Number(second));
        Number(other).Should().NotBe(Number(first));
        _simulator.State.Orders.Should().HaveCount(2);
        _simulator.State.Find("E-9")!.Submissions.Should().Be(2);
    }

    [Fact]
    public async Task La_anulacion_C_marca_la_orden_y_una_inexistente_se_rechaza()
    {
        var token = await _client.LoginAsync();
        await _client.OrderAsync(Orders.Valid("E-1"), token);

        (await _client.OrderAsync(Orders.Cancel("E-1"), token)).Status.Should().Be(200);
        _simulator.State.Find("E-1")!.Cancelled.Should().BeTrue();
        (await _client.OrderAsync(Orders.Cancel("E-NO"), token)).Status.Should().Be(400);
    }

    [Fact]
    public async Task La_anulacion_exige_la_orden_completa_como_LOGAWARE_salvo_que_se_apague_CancelRequiresFullOrder()
    {
        var token = await _client.LoginAsync();
        await _client.OrderAsync(Orders.Valid("E-C"), token);

        var reply = await _client.OrderAsync(Orders.ShortCancel("E-C"), token);

        reply.Status.Should().Be(400);
        reply.Errors.Should().Contain(["ftlltl: obligatorio.", "valor: obligatorio.", "centroCostoCodigo: obligatorio."]);
        _simulator.State.Find("E-C")!.Cancelled.Should().BeFalse();

        (_options.CancelRequiresFullOrder, _options.RequireContactMail) = (false, false);
        (await _client.OrderAsync(Orders.ShortCancel("E-C"), token)).Status.Should().Be(200);
    }

    [Theory]
    [InlineData("SIM-REJECT-1", 200, false)]
    [InlineData("SIM-401-1", 401, false)]
    [InlineData("SIM-500-1", 500, false)]
    [InlineData("SIM-NONUM-1", 200, true)]
    public async Task Cada_escenario_responde_como_se_espera(string erp, int status, bool accepted)
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(Orders.Valid(erp), token);

        reply.Status.Should().Be(status);
        if (status == 200)
        {
            reply.Json.GetProperty("isSuccess").GetBoolean().Should().Be(accepted);
        }
    }

    [Fact]
    public async Task El_escenario_NONUM_acepta_sin_devolver_numero()
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(Orders.Valid("SIM-NONUM-2"), token);

        reply.Json.GetProperty("isSuccess").GetBoolean().Should().BeTrue();
        reply.Json.TryGetProperty("ortNumero", out _).Should().BeFalse();
    }

    [Fact]
    public async Task El_escenario_500ONCE_falla_la_primera_vez_y_acepta_despues()
    {
        var token = await _client.LoginAsync();

        (await _client.OrderAsync(Orders.Valid("SIM-500ONCE-1"), token)).Status.Should().Be(500);
        (await _client.OrderAsync(Orders.Valid("SIM-500ONCE-1"), token)).Status.Should().Be(200);
    }

    [Fact]
    public async Task El_escenario_429_responde_con_Retry_After_en_segundos_la_primera_vez_y_acepta_despues()
    {
        _options.RetryAfter = TimeSpan.FromSeconds(3);
        var token = await _client.LoginAsync();

        var first = await _client.OrderAsync(Orders.Valid("SIM-429-1"), token);
        var second = await _client.OrderAsync(Orders.Valid("SIM-429-1"), token);

        first.Status.Should().Be(429);
        first.RetryAfter.Should().Be("3");
        first.Json.GetProperty("isSuccess").GetBoolean().Should().BeFalse();
        second.Status.Should().Be(200);
        second.RetryAfter.Should().BeNull();
        _simulator.State.RateLimitedAt.Should().HaveCount(1);
    }

    [Fact]
    public async Task El_escenario_429_puede_enviar_Retry_After_como_fecha_HTTP_u_omitirlo()
    {
        _options.RetryAfter = TimeSpan.FromSeconds(90);
        _options.RetryAfterAsDate = true;
        var token = await _client.LoginAsync();

        var asDate = await _client.OrderAsync(Orders.Valid("SIM-429-2"), token);

        asDate.RetryAfter.Should().Be((T0 + TimeSpan.FromSeconds(90)).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        _options.OmitRetryAfter = true;
        (await _client.OrderAsync(Orders.Valid("SIM-429-3"), token)).RetryAfter.Should().BeNull();
    }

    [Fact]
    public async Task El_simulador_mide_el_ritmo_con_que_le_llaman_para_las_pruebas_del_limite()
    {
        var token = await _client.LoginAsync();
        for (var i = 0; i < 5; i++)
        {
            await _client.OrderAsync(Orders.Valid($"E-RATE-{i}"), token);
        }

        _simulator.State.Arrivals.Should().HaveCount(6);
        _simulator.State.Arrivals.Should().ContainSingle(a => a.Path == LogawareSimulatorApp.LoginPath);
        _simulator.State.Arrivals.Select(a => a.At).Should().BeInAscendingOrder();
        _simulator.State.MostArrivalsIn(TimeSpan.FromMinutes(1)).Should().Be(6);
        _simulator.State.MostArrivalsIn(TimeSpan.FromMinutes(1), LogawareSimulatorApp.TransportOrderPath).Should().Be(5, "la ruta se anota relativa al prefijo de la API");
        FluentActions.Invoking(() => _simulator.State.MostArrivalsIn(TimeSpan.Zero)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task El_escenario_GARBAGE_responde_algo_que_no_es_JSON()
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(Orders.Valid("SIM-GARBAGE-1"), token);

        reply.Status.Should().Be(200);
        FluentActions.Invoking(() => JsonDocument.Parse(reply.Body)).Should().Throw<JsonException>();
    }

    [Fact]
    public async Task El_escenario_PLANNED_acepta_el_alta_y_rechaza_el_cambio_y_la_anulacion()
    {
        var token = await _client.LoginAsync();

        (await _client.OrderAsync(Orders.Valid("SIM-PLANNED-1"), token)).Status.Should().Be(200);
        var change = await _client.OrderAsync(Orders.Valid("SIM-PLANNED-1"), token);
        var cancel = await _client.OrderAsync(Orders.Cancel("SIM-PLANNED-1"), token);

        change.Status.Should().Be(400);
        change.Errors[0].Should().Contain("planificada");
        change.Json.GetProperty("isSuccess").GetBoolean().Should().BeFalse();
        cancel.Status.Should().Be(400);
    }

    [Fact]
    public async Task Los_escenarios_de_demora_responden_tarde_o_no_responden_a_tiempo()
    {
        var token = await _client.LoginAsync();

        var started = DateTimeOffset.UtcNow;
        (await _client.OrderAsync(Orders.Valid("SIM-LATE-1"), token)).Status.Should().Be(200);
        (DateTimeOffset.UtcNow - started).Should().BeGreaterThan(TimeSpan.FromMilliseconds(100));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(100));
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, _simulator.ApiBaseUrl + LogawareSimulatorApp.TransportOrderPath)
        {
            Content = new StringContent(Orders.Valid("SIM-TIMEOUT-1"), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new("Bearer", token);

        await FluentActions.Awaiting(() => http.SendAsync(request, cts.Token)).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task El_ejemplo_UNITST_cumple_el_esquema_del_Swagger_y_se_acepta()
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(LogawareSimulatorApp.Example(), token);

        reply.Status.Should().Be(200, reply.Body);
        OrtContract.Check(JsonDocument.Parse(LogawareSimulatorApp.Example()).RootElement, cancelRequiresFullOrder: true).Should().BeEmpty();
    }

    [Fact]
    public async Task El_contrato_rechaza_obligatorios_vacios_largos_excedidos_minimos_y_fechas_erroneas_con_la_ruta_del_campo()
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(
            Orders.Valid("E-X", h =>
            {
                h["clienteDctoIdentidadNumero"] = string.Empty;
                h["erpCodigo"] = new string('A', 21);
                h["valor"] = 0.5m;
                h["fechaInicioReq"] = "15/01/2026";
                h["localRecojos"] = new object[] { new { localRecojoNombre = "Deposito", localRecojoDireccion = "Av 1", localRecojoUbigeo = "070101", localRecojoLatitud = "0.0", ventanaHorariaInicio = "2026-01-15T08:30", ventanaHorariaFin = "2026-01-15T09:30" } };
            }),
            token);

        reply.Status.Should().Be(400);
        reply.Json.GetProperty("isSuccess").GetBoolean().Should().BeFalse();
        reply.Errors.Should().Contain([
            "clienteDctoIdentidadNumero: obligatorio.",
            "erpCodigo: excede 20 caracteres.",
            "valor: menor que el mínimo 1.",
            "fechaInicioReq: formato de fecha inválido.",
            "localRecojos[0].localRecojoLongitud: obligatorio.",
        ]);
    }

    [Fact]
    public async Task Una_orden_que_no_es_un_objeto_o_un_cuerpo_ilegible_es_un_rechazo_400()
    {
        var token = await _client.LoginAsync();

        (await _client.OrderAsync("[]", token)).Status.Should().Be(400);
        (await _client.OrderAsync("no es json", token)).Status.Should().Be(400, "con el token en la cabecera, un cuerpo ilegible es un 400");
        (await _client.OrderAsync("{}", token)).Errors.Should().Contain("erpCodigo: obligatorio para identificar la orden.");
    }

    [Fact]
    public async Task CLI_01_por_GET_filtra_por_identificador_y_data_vacia_es_no_existe()
    {
        var token = await _client.LoginAsync();

        var known = await _client.GetAsync(LogawareSimulatorApp.CustomerPath, """{"identificador":"20104420282"}""", token);
        var unknown = await _client.GetAsync(LogawareSimulatorApp.CustomerPath, """{"identificador":"20999999991"}""", token);
        var all = await _client.GetAsync(LogawareSimulatorApp.CustomerPath, "{}", token);

        known.Status.Should().Be(200);
        known.Json.GetProperty("isSuccess").GetBoolean().Should().BeTrue();
        var client = known.Json.GetProperty("data").EnumerateArray().Should().ContainSingle().Subject;
        client.GetProperty("identificador").GetString().Should().Be("20104420282");
        client.GetProperty("nombre").GetString().Should().Be("AGROINDUSTRIAS AIB S.A");
        unknown.Status.Should().Be(200);
        unknown.Json.GetProperty("data").GetArrayLength().Should().Be(0, "no existe = data vacía, no un 404");
        all.Json.GetProperty("data").GetArrayLength().Should().Be(_options.KnownCustomers.Count);
        (await _client.GetAsync(LogawareSimulatorApp.CustomerPath, """{"identificador":"20555555555"}""", token)).Status.Should().Be(500);
        (await _client.GetAsync(LogawareSimulatorApp.CustomerPath, """{"identificador":"20104420282"}""", null)).Status.Should().Be(401);
    }

    [Fact]
    public async Task PRO_01_por_GET_sin_cuerpo_lista_todos_los_proveedores_con_los_de_UNITST()
    {
        var token = await _client.LoginAsync();

        var reply = await _client.GetAsync(LogawareSimulatorApp.CarrierPath, null, token);

        reply.Status.Should().Be(200);
        var suppliers = reply.Json.GetProperty("data").EnumerateArray().ToList();
        suppliers.Select(s => s.GetProperty("identificador").GetString()).Should().BeEquivalentTo(_options.KnownCarriers);
        suppliers.Should().Contain(s => s.GetProperty("identificador").GetString() == "20601258481" && s.GetProperty("nombre").GetString() == "N TRANS S.A.C.");
        suppliers.Should().Contain(s => s.GetProperty("identificador").GetString() == "20609452693" && s.GetProperty("nombre").GetString() == "LOGISTICA HERELSA S.A.C.");
        suppliers[0].EnumerateObject().Select(p => p.Name).Should().Equal("proveedorGUID", "numero", "nombre", "erpCodigo", "identificador", "propiedad", "tipo");
        (await _client.GetAsync(LogawareSimulatorApp.CarrierPath, null, null)).Status.Should().Be(401);
    }

    [Fact]
    public async Task Recover_hace_que_el_escenario_500_deje_de_fallar_por_orden_o_para_todas_y_Reset_lo_deja_caido()
    {
        var token = await _client.LoginAsync();
        using var http = Control();
        (await _client.OrderAsync(Orders.Valid("SIM-500-REC"), token)).Status.Should().Be(500);
        (await _client.OrderAsync(Orders.Valid("SIM-500-OTRA"), token)).Status.Should().Be(500);

        (await http.PostAsync("/sim/recover?erp=SIM-500-REC", null, TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();
        (await _client.OrderAsync(Orders.Valid("SIM-500-REC"), token)).Status.Should().Be(200, "LOGAWARE se restableció para esa orden");
        (await _client.OrderAsync(Orders.Valid("SIM-500-OTRA"), token)).Status.Should().Be(500, "las demás siguen cayendo");
        (await http.PostAsync("/sim/recover", null, TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();
        (await _client.OrderAsync(Orders.Valid("SIM-500-OTRA"), token)).Status.Should().Be(200, "sin erp se restablece para todas");

        (await http.PostAsync("/sim/reset", null, TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();
        (await _client.OrderAsync(Orders.Valid("SIM-500-REC"), await _client.LoginAsync())).Status.Should().Be(500);
    }

    [Fact]
    public async Task Reset_deja_el_simulador_como_nuevo_y_el_ejemplo_y_el_Swagger_se_exponen()
    {
        var token = await _client.LoginAsync();
        await _client.OrderAsync(Orders.Valid("E-1"), token);
        using var http = Control();

        (await http.PostAsync("/sim/reset", null, TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();
        var state = JsonDocument.Parse(await http.GetStringAsync("/sim/state", TestContext.Current.CancellationToken)).RootElement;
        var example = await http.GetStringAsync("/sim/example", TestContext.Current.CancellationToken);
        var swagger = await http.GetStringAsync("/sim/swagger", TestContext.Current.CancellationToken);

        state.GetProperty("logins").GetInt32().Should().Be(0);
        state.GetProperty("failedLogins").GetInt32().Should().Be(0);
        state.GetProperty("orders").GetArrayLength().Should().Be(0);
        state.GetProperty("arrivals").GetInt32().Should().Be(0);
        example.Should().Contain("localRecojoLongitud").And.Contain("20104420282").And.NotContain("cabecera");
        swagger.Should().Contain(OrtContract.RequestSchema);
        (await http.GetAsync("/health", TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();
    }

    [Theory]
    [InlineData(null, Scenario.Accept)]
    [InlineData("ERP-1", Scenario.Accept)]
    [InlineData("SIM-REJECT-1", Scenario.Reject)]
    [InlineData("SIM-PLANNED-2", Scenario.Planned)]
    [InlineData("SIM-429-1", Scenario.RateLimited)]
    [InlineData("SIM-XYZ-1", Scenario.Accept)]
    [InlineData("SIM", Scenario.Accept)]
    public void El_escenario_sale_del_erpCodigo(string? erp, Scenario expected)
    {
        Scenarios.Of(erp).Should().Be(expected);
    }
}
