using System.Net;
using System.Text.Json;
using FluentAssertions;
using Unimar.Shells.Net.Sessions;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>
/// La recuperación reactiva de la sesión (CA-XMS-011 a 013): ante un error de autenticación se invalida el token, se vuelve a
/// autenticar UNA sola vez y se repite la llamada con el mismo cuerpo; si el error persiste, es una falla técnica.
/// </summary>
public sealed class ApiClientTest : IAsyncLifetime
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private SimulatorOptions _simulatorOptions = new();
    private RunningSimulator _simulator = null!;
    private LogawareConnection _connection = null!;

    public async ValueTask InitializeAsync() => await StartAsync(new SimulatorOptions(), null);

    public async ValueTask DisposeAsync()
    {
        _connection.Dispose();
        await _simulator.DisposeAsync();
    }

    private async Task StartAsync(SimulatorOptions simulator, Action<LogawareOptions>? change)
    {
        if (_simulator is not null)
        {
            _connection.Dispose();
            await _simulator.DisposeAsync();
        }

        _simulatorOptions = simulator;
        (_simulator, _connection) = await Kit.StartAsync(simulator, change);
    }

    private static LogawareCommand Order(string erp) =>
        new(new LogawareCall(Kit.Adapter, Kit.Adapter, "/api/TransportOrder/TransportOrder-06"), Orders.Valid(erp));

    [Fact]
    public async Task Con_sesion_vigente_la_llamada_se_hace_una_vez_con_un_solo_inicio_de_sesion()
    {
        var session = await _connection.Session.AcquireAsync(Cancel);

        var reply = await _connection.Api.PostAsync(Order("E-1"), session, Cancel);

        reply.Kind.Should().Be(ReplyKind.Success);
        _simulator.State.Logins.Should().Be(1);
    }

    [Fact]
    public async Task Con_el_token_vencido_se_autentica_de_nuevo_una_vez_y_repite_con_el_mismo_erpCodigo_sin_duplicar()
    {
        var session = await _connection.Session.AcquireAsync(Cancel);
        using var http = new HttpClient { BaseAddress = new Uri(_simulator.BaseUrl) };
        await http.PostAsync("/sim/expire-tokens", null, Cancel);

        var reply = await _connection.Api.PostAsync(Order("E-2"), session, Cancel);

        reply.Kind.Should().Be(ReplyKind.Success);
        _simulator.State.Logins.Should().Be(2, "un inicio de sesión al arrancar y uno solo de recuperación");
        _simulator.State.Orders.Should().ContainSingle(o => o.ErpCodigo == "E-2" && o.Submissions == 1, "el token inválido nunca llegó a crear la orden");
    }

    [Fact]
    public async Task Si_LOGAWARE_avisa_de_la_sesion_invalida_solo_con_texto_tambien_se_recupera()
    {
        await StartAsync(new SimulatorOptions { AuthFailure = AuthFailureStyle.TextOnly }, null);
        var session = await _connection.Session.AcquireAsync(Cancel);
        using var http = new HttpClient { BaseAddress = new Uri(_simulator.BaseUrl) };
        await http.PostAsync("/sim/expire-tokens", null, Cancel);

        var reply = await _connection.Api.PostAsync(Order("E-3"), session, Cancel);

        reply.Kind.Should().Be(ReplyKind.Success);
        _simulator.State.Logins.Should().Be(2);
    }

    [Fact]
    public async Task Si_el_error_de_autenticacion_persiste_tras_volver_a_autenticarse_es_falla_tecnica_con_un_solo_reintento()
    {
        var session = await _connection.Session.AcquireAsync(Cancel);

        var act = () => _connection.Api.PostAsync(Order("SIM-401-1"), session, Cancel);

        await act.Should().ThrowAsync<LogawareUnavailableException>().WithMessage("*sigue rechazando la sesión*");
        _simulator.State.Logins.Should().Be(2, "no hay tormenta de inicios de sesión: uno al arrancar y uno de recuperación");
    }

    [Fact]
    public async Task Varias_llamadas_a_la_vez_con_el_token_vencido_hacen_un_solo_inicio_de_sesion_de_recuperacion()
    {
        var session = await _connection.Session.AcquireAsync(Cancel);
        using var http = new HttpClient { BaseAddress = new Uri(_simulator.BaseUrl) };
        await http.PostAsync("/sim/expire-tokens", null, Cancel);

        var replies = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => _connection.Api.PostAsync(Order($"E-P{i}"), session, Cancel)));

        replies.Should().OnlyContain(r => r.Kind == ReplyKind.Success);
        _simulator.State.Logins.Should().Be(2, "CA-XMS-012: un solo inicio de sesión");
        _simulator.State.Orders.Should().HaveCount(12);
    }

    [Fact]
    public async Task Los_inicios_de_sesion_salen_en_la_metrica_de_la_shell_filtrables_por_el_codigo_del_adaptador()
    {
        using var probe = new SessionLoginProbe();
        var session = await _connection.Session.AcquireAsync(Cancel);
        using var http = new HttpClient { BaseAddress = new Uri(_simulator.BaseUrl) };
        await http.PostAsync("/sim/expire-tokens", null, Cancel);

        await _connection.Api.PostAsync(Order("E-M1"), session, Cancel);

        probe.ReasonsOf(Kit.Adapter.Value).Should().Contain(["initial", "reactive"]);
    }

    [Fact]
    public async Task El_token_puede_viajar_en_el_cuerpo_si_asi_se_configura()
    {
        await StartAsync(new SimulatorOptions(), o => o.TokenPlacement = TokenPlacement.BodyField);
        var session = await _connection.Session.AcquireAsync(Cancel);

        var reply = await _connection.Api.PostAsync(Order("E-B"), session, Cancel);

        reply.Kind.Should().Be(ReplyKind.Success);
    }

    [Fact]
    public async Task Sin_token_en_la_sesion_el_cliente_lo_pide_al_gestor()
    {
        var reply = await _connection.Api.PostAsync(Order("E-N"), ProviderSession.None, Cancel);

        reply.Kind.Should().Be(ReplyKind.Success);
        _simulator.State.Logins.Should().Be(1);
    }

    [Theory]
    [InlineData("SIM-REJECT-1", ReplyKind.Business)]
    [InlineData("SIM-500-1", ReplyKind.Transient)]
    [InlineData("SIM-GARBAGE-1", ReplyKind.Unclassified)]
    public async Task La_respuesta_de_cada_escenario_se_interpreta(string erp, ReplyKind expected)
    {
        var session = await _connection.Session.AcquireAsync(Cancel);

        var reply = await _connection.Api.PostAsync(Order(erp), session, Cancel);

        reply.Kind.Should().Be(expected);
    }

    [Fact]
    public async Task Una_respuesta_tardia_pero_valida_se_acepta_si_llega_dentro_del_plazo()
    {
        await StartAsync(new SimulatorOptions { LateDelay = TimeSpan.FromMilliseconds(300) }, null);
        var session = await _connection.Session.AcquireAsync(Cancel);

        var reply = await _connection.Api.PostAsync(Order("SIM-LATE-1"), session, Cancel);

        reply.Kind.Should().Be(ReplyKind.Success);
    }

    [Fact]
    public async Task Una_demora_mayor_que_el_plazo_es_indisponibilidad()
    {
        _simulatorOptions = new SimulatorOptions { TimeoutDelay = TimeSpan.FromSeconds(20) };
        (_simulator, _connection) = (await RunningSimulator.StartAsync(_simulatorOptions, new ManualTimeProvider(Kit.T0)), null!);
        _connection = Kit.Connect(Kit.Runtime(Kit.Options(_simulator.BaseUrl), new ManualTimeProvider(Kit.T0), TimeSpan.FromMilliseconds(250)));
        var session = await _connection.Session.AcquireAsync(Cancel);

        var act = () => _connection.Api.PostAsync(Order("SIM-TIMEOUT-1"), session, Cancel);

        await act.Should().ThrowAsync<LogawareUnavailableException>().WithMessage("*plazo*");
    }

    [Fact]
    public async Task Los_argumentos_nulos_se_rechazan()
    {
        var act = () => _connection.Api.PostAsync(null!, ProviderSession.None, Cancel);

        await act.Should().ThrowAsync<ArgumentNullException>();
        _ = JsonDocument.Parse("{}");
        _ = HttpStatusCode.OK;
    }
}

/// <summary>Recoge <c>unimar.sessions.logins</c> de la shell con su etiqueta de sesión y de motivo.</summary>
internal sealed class SessionLoginProbe : IDisposable
{
    private readonly System.Diagnostics.Metrics.MeterListener _listener = new();
    private readonly List<(string? Name, string? Reason)> _seen = [];

    public SessionLoginProbe()
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == SessionMetrics.MeterName && instrument.Name == SessionMetrics.LoginsName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>(OnMeasurement);
        _listener.Start();
    }

    public IReadOnlyList<string?> ReasonsOf(string name)
    {
        lock (_seen)
        {
            return _seen.Where(m => m.Name == name).Select(m => m.Reason).ToList();
        }
    }

    public void Dispose() => _listener.Dispose();

#pragma warning disable S107 // La firma de cuatro parámetros la impone MeasurementCallback<long>.
    private void OnMeasurement(System.Diagnostics.Metrics.Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state)
    {
        string? name = null, reason = null;
        foreach (var tag in tags)
        {
            if (tag.Key == SessionMetrics.NameTag) { name = tag.Value as string; }
            if (tag.Key == SessionMetrics.ReasonTag) { reason = tag.Value as string; }
        }

        lock (_seen) { _seen.Add((name, reason)); }
    }
#pragma warning restore S107
}
