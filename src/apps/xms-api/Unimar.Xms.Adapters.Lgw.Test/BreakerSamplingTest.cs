using System.Net;
using FluentAssertions;
using Unimar.Shells.Net.Resilience;
using Unimar.Shells.Net.Sessions;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>
/// El circuit breaker mide llamadas HTTP reales a LOGAWARE, no pasos de la tubería: cada POST es una muestra, un acierto de
/// caché de CLI-01 no lo es, y solo cuentan como fallo los casos de indisponibilidad de D-020 (D-010).
/// </summary>
public sealed class BreakerSamplingTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private sealed class RecordingBreaker : IKeyedCircuitBreaker
    {
        public int Samples { get; private set; }

        public int Failures { get; private set; }

        public bool Open { get; set; }

        public List<string> Keys { get; } = [];

        public async ValueTask<T> ExecuteAsync<T>(string key, Func<CancellationToken, ValueTask<T>> action, CancellationToken cancellationToken = default)
        {
            Keys.Add(key);
            if (Open)
            {
                throw new CircuitOpenException(key);
            }

            Samples++;
            try
            {
                return await action(cancellationToken);
            }
            catch (ProviderUnavailableException)
            {
                Failures++;
                throw;
            }
        }
    }

    private static LogawareTransport Transport(StubHandler handler, RecordingBreaker breaker, TimeSpan? timeout = null) =>
        new(new HttpClient(handler), timeout ?? TimeSpan.FromSeconds(5), breaker);

    private static readonly LogawareCall Call = new(LogawareCalls.Customer, Kit.Adapter, HttpMethod.Get, new Uri("http://stub.invalid/test-api/clientes"));

    [Theory]
    [InlineData(HttpStatusCode.OK, 0)]
    [InlineData(HttpStatusCode.BadRequest, 0)]
    [InlineData(HttpStatusCode.Forbidden, 1)]
    [InlineData(HttpStatusCode.NotFound, 1)]
    [InlineData(HttpStatusCode.RequestTimeout, 1)]
    [InlineData(HttpStatusCode.TooManyRequests, 1)]
    [InlineData(HttpStatusCode.InternalServerError, 1)]
    [InlineData(HttpStatusCode.ServiceUnavailable, 1)]
    public async Task Cada_llamada_HTTP_es_una_muestra_y_solo_la_indisponibilidad_es_fallo_y_la_respuesta_sigue_llegando(HttpStatusCode status, int failures)
    {
        var breaker = new RecordingBreaker();

        var reply = await Transport(StubHandler.Json(status, "{}"), breaker).SendAsync(Call, new LogawareRequest("{}"), Cancel);

        reply.Status.Should().Be((int)status);
        breaker.Samples.Should().Be(1);
        breaker.Failures.Should().Be(failures);
        breaker.Keys.Should().Equal(Kit.Adapter.Value);
    }

    [Theory]
    [InlineData("LGW-ORT-06", HttpStatusCode.OK, 0)]
    [InlineData("LGW-ORT-06", HttpStatusCode.BadRequest, 0)]
    [InlineData("LGW-ORT-06", HttpStatusCode.Unauthorized, 0)]
    [InlineData("LGW-ORT-06", HttpStatusCode.Forbidden, 1)]
    [InlineData("LGW-ORT-06", HttpStatusCode.NotFound, 1)]
    [InlineData("LGW-LO-01", HttpStatusCode.OK, 0)]
    [InlineData("LGW-LO-01", HttpStatusCode.Unauthorized, 1)]
    [InlineData("LGW-LO-01", HttpStatusCode.BadRequest, 1)]
    [InlineData("LGW-CLI-01", HttpStatusCode.NotFound, 1)]
    [InlineData("LGW-CLI-01", HttpStatusCode.OK, 0)]
    [InlineData("LGW-PRO-01", HttpStatusCode.NotFound, 1)]
    [InlineData("LGW-PRO-01", HttpStatusCode.Forbidden, 1)]
    [InlineData("LGW-PRO-01", HttpStatusCode.BadRequest, 0)]
    [InlineData("LGW-PRO-01", HttpStatusCode.InternalServerError, 1)]
    public async Task Toda_llamada_cuenta_403_404_y_el_rechazo_de_credenciales_como_indisponibilidad(string code, HttpStatusCode status, int failures)
    {
        var breaker = new RecordingBreaker();
        var call = new LogawareCall(AdapterCode.Parse(code), Kit.Adapter, HttpMethod.Post, new Uri("http://stub.invalid/x"));

        await Transport(StubHandler.Json(status, "{}"), breaker).SendAsync(call, new LogawareRequest("{}"), Cancel);

        breaker.Failures.Should().Be(failures);
    }

    [Fact]
    public async Task Un_corte_de_red_es_un_fallo_y_el_llamador_sigue_viendo_la_misma_excepcion()
    {
        var breaker = new RecordingBreaker();
        var handler = new StubHandler((_, _) => throw new HttpRequestException("sin ruta"));

        var act = () => Transport(handler, breaker).SendAsync(Call, new LogawareRequest("{}"), Cancel);

        await act.Should().ThrowAsync<LogawareUnavailableException>().WithMessage("*no se pudo conectar*");
        breaker.Failures.Should().Be(1);
    }

    [Fact]
    public async Task Un_plazo_agotado_es_un_fallo_y_el_llamador_sigue_viendo_la_misma_excepcion()
    {
        var breaker = new RecordingBreaker();
        var handler = new StubHandler(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var act = () => Transport(handler, breaker, TimeSpan.FromMilliseconds(100)).SendAsync(Call, new LogawareRequest("{}"), Cancel);

        await act.Should().ThrowAsync<LogawareUnavailableException>().WithMessage("*dentro del plazo*");
        breaker.Failures.Should().Be(1);
    }

    [Fact]
    public async Task Con_el_circuito_abierto_no_sale_ninguna_llamada()
    {
        var breaker = new RecordingBreaker { Open = true };
        var handler = StubHandler.Json(HttpStatusCode.OK, "{}");

        var act = () => Transport(handler, breaker).SendAsync(Call, new LogawareRequest("{}"), Cancel);

        await act.Should().ThrowAsync<CircuitOpenException>();
        handler.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Un_acierto_de_cache_de_CLI_01_no_es_una_muestra_del_circuito()
    {
        var breaker = new RecordingBreaker();
        var time = new ManualTimeProvider(Kit.T0);
        var handler = StubHandler.Json(HttpStatusCode.OK, Kit.Envelope(new[] { new { identificador = "20100412447" } }));
        var runtime = Kit.Runtime(Kit.Options("http://stub.invalid"), time);
        var transport = Transport(handler, breaker);
        var sessions = Kit.Sessions(transport, runtime);
        var directory = new LogawareCustomerDirectory(new LogawareApiClient(transport, sessions, runtime), runtime);
        var session = new ProviderSession("tok");

        for (var i = 0; i < 5; i++)
        {
            (await directory.ExistsAsync("20100412447", session, Cancel)).Should().BeTrue();
        }

        handler.Calls.Should().Be(1);
        breaker.Samples.Should().Be(1, "las cuatro comprobaciones restantes salieron de la caché y no llamaron a LOGAWARE");
    }
}
