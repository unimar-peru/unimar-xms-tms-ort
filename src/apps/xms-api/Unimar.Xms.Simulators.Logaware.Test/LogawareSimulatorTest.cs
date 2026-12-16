using System.Text.Json;
using FluentAssertions;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Simulators.Logaware.Test;

/// <summary>El simulador de LOGAWARE: LO-01 con vencimiento, CLI-01 y ORT-06 con todos sus escenarios y el contrato del PDF v3.</summary>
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

    [Fact]
    public async Task LO_01_emite_un_token_con_credenciales_validas_y_rechaza_las_invalidas()
    {
        var token = await _client.LoginAsync();

        token.Should().NotBeNullOrEmpty();
        _simulator.State.Logins.Should().Be(1);
        var bad = await _client.PostAsync(LogawareSimulatorApp.LoginPath, """{"usuario":"x","clave":"y"}""", null);
        bad.Status.Should().Be(401);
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
    public async Task El_token_vence_a_los_20_minutos_con_el_reloj_comprimido()
    {
        var token = await _client.LoginAsync();
        (await _client.OrderAsync(Orders.Valid("E-1"), token)).Status.Should().Be(200);

        _time.Advance(TimeSpan.FromMinutes(19));
        (await _client.OrderAsync(Orders.Valid("E-2"), token)).Status.Should().Be(200);
        _time.Advance(TimeSpan.FromMinutes(2));
        var expired = await _client.OrderAsync(Orders.Valid("E-3"), token);

        expired.Status.Should().Be(401);
        expired.Json.GetProperty("errores")[0].GetString().Should().Contain("Token");
    }

    [Fact]
    public async Task Los_tokens_se_pueden_expirar_a_la_fuerza_y_sin_token_no_hay_acceso()
    {
        var token = await _client.LoginAsync();
        using var http = new HttpClient { BaseAddress = new Uri(_simulator.BaseUrl) };
        (await http.PostAsync("/sim/expire-tokens", null, TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();

        (await _client.OrderAsync(Orders.Valid("E-1"), token)).Status.Should().Be(401);
        (await _client.OrderAsync(Orders.Valid("E-1"), null)).Status.Should().Be(401);
    }

    [Fact]
    public async Task El_token_tambien_se_acepta_como_campo_del_cuerpo()
    {
        var token = await _client.LoginAsync();
        var body = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Orders.Valid("E-1"))!;
        var withToken = JsonSerializer.Serialize(new Dictionary<string, object> { ["token"] = token, ["cabecera"] = body["cabecera"] });

        (await _client.OrderAsync(withToken, null)).Status.Should().Be(200);
    }

    [Fact]
    public async Task El_aviso_de_sesion_invalida_puede_ser_solo_texto()
    {
        _options.AuthFailure = AuthFailureStyle.TextOnly;

        var denied = await _client.OrderAsync(Orders.Valid("E-1"), "token-malo");

        denied.Status.Should().Be(200);
        denied.Json.GetProperty("resultado").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task LO_01_informa_la_expiracion_solo_si_se_le_pide()
    {
        _options.InformExpiry = true;
        var reply = await _client.PostAsync(LogawareSimulatorApp.LoginPath, """{"usuario":"simulador","clave":"simulador"}""", null);

        reply.Json.GetProperty("expiraEn").GetInt32().Should().Be(1200);
    }

    [Fact]
    public async Task Reenviar_el_mismo_erpCodigo_actualiza_y_no_crea_otra_orden()
    {
        var token = await _client.LoginAsync();

        var first = await _client.OrderAsync(Orders.Valid("E-9"), token);
        var second = await _client.OrderAsync(Orders.Valid("E-9"), token);
        var other = await _client.OrderAsync(Orders.Valid("E-10"), token);

        first.Json.GetProperty("numero").GetString().Should().Be(second.Json.GetProperty("numero").GetString());
        other.Json.GetProperty("numero").GetString().Should().NotBe(first.Json.GetProperty("numero").GetString());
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
            reply.Json.GetProperty("resultado").GetBoolean().Should().Be(accepted);
        }
    }

    [Fact]
    public async Task El_escenario_NONUM_acepta_sin_devolver_numero()
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(Orders.Valid("SIM-NONUM-2"), token);

        reply.Json.TryGetProperty("numero", out _).Should().BeFalse();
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

        _simulator.State.Arrivals.Should().HaveCount(6).And.OnlyContain(a => a.Path.StartsWith("/api/", StringComparison.Ordinal));
        _simulator.State.Arrivals.Select(a => a.At).Should().BeInAscendingOrder();
        _simulator.State.MostArrivalsIn(TimeSpan.FromMinutes(1)).Should().Be(6);
        _simulator.State.MostArrivalsIn(TimeSpan.FromMinutes(1), LogawareSimulatorApp.TransportOrderPath).Should().Be(5);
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
        change.Json.GetProperty("errores")[0].GetString().Should().Contain("planificada");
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
        using var http = new HttpClient { BaseAddress = new Uri(_simulator.BaseUrl) };
        using var request = new HttpRequestMessage(HttpMethod.Post, LogawareSimulatorApp.TransportOrderPath)
        {
            Content = new StringContent(Orders.Valid("SIM-TIMEOUT-1"), System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new("Bearer", token);

        await FluentActions.Awaiting(() => http.SendAsync(request, cts.Token)).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task El_ejemplo_del_PDF_v3_cumple_el_contrato_y_se_acepta()
    {
        var token = await _client.LoginAsync();
        var example = JsonSerializer.Deserialize<Dictionary<string, JsonElement[]>>(LogawareSimulatorApp.Example())!;
        var header = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(example["cabecera"][0].GetRawText())!;
        header.Remove("evento");
        var body = JsonSerializer.Serialize(new { cabecera = new[] { header } });

        var reply = await _client.OrderAsync(body, token);

        reply.Status.Should().Be(200, reply.Body);
    }

    [Fact]
    public async Task El_contrato_rechaza_obligatorios_vacios_largos_excedidos_y_formatos_de_fecha_erroneos()
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(
            Orders.Valid("E-X", h =>
            {
                h["clienteDctoIdentidadNumero"] = string.Empty;
                h["erpCodigo"] = new string('A', 21);
                h["valor"] = 0.5m;
                h["prioridadNombre"] = "URGENTE";
                h["fechaInicioReq"] = "2026-01-15T08:30";
            }),
            token);

        reply.Status.Should().Be(400);
        var errors = reply.Json.GetProperty("errores").EnumerateArray().Select(e => e.GetString()!).ToList();
        errors.Should().Contain(e => e.StartsWith("clienteDctoIdentidadNumero", StringComparison.Ordinal));
        errors.Should().Contain(e => e.StartsWith("erpCodigo", StringComparison.Ordinal));
        errors.Should().Contain(e => e.StartsWith("valor", StringComparison.Ordinal));
        errors.Should().Contain(e => e.StartsWith("prioridadNombre", StringComparison.Ordinal));
        errors.Should().Contain(e => e.StartsWith("fechaInicioReq", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Una_cabecera_ausente_o_un_cuerpo_ilegible_es_un_rechazo_400()
    {
        var token = await _client.LoginAsync();

        (await _client.OrderAsync("{}", token)).Status.Should().Be(400);
        (await _client.OrderAsync("no es json", token)).Status.Should().Be(400, "con el token en la cabecera, un cuerpo ilegible es un 400");
    }

    [Fact]
    public async Task CLI_01_reconoce_los_RUC_conocidos_y_rechaza_los_demas()
    {
        var token = await _client.LoginAsync();

        (await _client.PostAsync(LogawareSimulatorApp.CustomerPath, """{"numeroIdentificacion":"20100412447"}""", token)).Status.Should().Be(200);
        (await _client.PostAsync(LogawareSimulatorApp.CustomerPath, """{"numeroIdentificacion":"20999999991"}""", token)).Status.Should().Be(404);
        (await _client.PostAsync(LogawareSimulatorApp.CustomerPath, """{"numeroIdentificacion":"20555555555"}""", token)).Status.Should().Be(500);
        (await _client.PostAsync(LogawareSimulatorApp.CustomerPath, """{"numeroIdentificacion":"20100412447"}""", null)).Status.Should().Be(401);
    }

    [Fact]
    public async Task PRO_01_reconoce_los_transportistas_conocidos_y_rechaza_los_demas()
    {
        var token = await _client.LoginAsync();

        (await _client.PostAsync(LogawareSimulatorApp.CarrierPath, """{"numeroIdentificacion":"20512345671"}""", token)).Status.Should().Be(200);
        (await _client.PostAsync(LogawareSimulatorApp.CarrierPath, """{"numeroIdentificacion":"20601234565"}""", token)).Status.Should().Be(200);
        (await _client.PostAsync(LogawareSimulatorApp.CarrierPath, """{"numeroIdentificacion":"20600000005"}""", token)).Status.Should().Be(404);
        (await _client.PostAsync(LogawareSimulatorApp.CarrierPath, """{"numeroIdentificacion":"20100412447"}""", token)).Status.Should().Be(404, "un cliente conocido no es por eso un proveedor");
        (await _client.PostAsync(LogawareSimulatorApp.CarrierPath, $$"""{"numeroIdentificacion":"{{LogawareSimulatorApp.FailingDocument}}"}""", token)).Status.Should().Be(500);
        (await _client.PostAsync(LogawareSimulatorApp.CarrierPath, """{"numeroIdentificacion":"20512345671"}""", null)).Status.Should().Be(401);
    }

    [Fact]
    public async Task Recover_hace_que_el_escenario_500_deje_de_fallar_por_orden_o_para_todas_y_Reset_lo_deja_caido()
    {
        var token = await _client.LoginAsync();
        using var http = new HttpClient { BaseAddress = new Uri(_simulator.BaseUrl) };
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
    public async Task Reset_deja_el_simulador_como_nuevo_y_el_ejemplo_se_expone()
    {
        var token = await _client.LoginAsync();
        await _client.OrderAsync(Orders.Valid("E-1"), token);
        using var http = new HttpClient { BaseAddress = new Uri(_simulator.BaseUrl) };

        (await http.PostAsync("/sim/reset", null, TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();
        var state = JsonDocument.Parse(await http.GetStringAsync("/sim/state", TestContext.Current.CancellationToken)).RootElement;
        var example = await http.GetStringAsync("/sim/example", TestContext.Current.CancellationToken);

        state.GetProperty("logins").GetInt32().Should().Be(0);
        state.GetProperty("orders").GetArrayLength().Should().Be(0);
        state.GetProperty("arrivals").GetInt32().Should().Be(0);
        example.Should().Contain("ortRECLocalLongitud");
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
