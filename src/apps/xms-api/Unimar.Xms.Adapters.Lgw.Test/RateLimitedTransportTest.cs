using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>
/// El transporte con el limitador de llamadas (D-033): el turno se pide antes del circuito y del plazo HTTP, el tope agotado es
/// indisponibilidad que no toca el circuito, y un 429 pausa el limitador con su <c>Retry-After</c> (segundos o fecha).
/// </summary>
public sealed class RateLimitedTransportTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly LogawareCall Order = new(AdapterCode.Parse("LGW-ORT-06"), Kit.Adapter, HttpMethod.Post, new Uri("http://stub.invalid/orden"));

    /// <summary>Limitador de pruebas: deja pasar tras lo que se le indique y anota las claves y las pausas.</summary>
    private sealed class FakeLimiter(Func<Task>? turn = null) : ICallRateLimiter, IRateLimitPause
    {
        public List<string> Asked { get; } = [];

        public List<TimeSpan?> Pauses { get; } = [];

        public async ValueTask WaitForTurnAsync(string key, CancellationToken cancellationToken = default)
        {
            Asked.Add(key);
            if (turn is not null)
            {
                await turn();
            }
        }

        public void Pause(string key, TimeSpan? retryAfter) => Pauses.Add(retryAfter);
    }

    private sealed class CountingBreaker : IKeyedCircuitBreaker
    {
        public int Samples { get; private set; }

        public int Failures { get; private set; }

        public async ValueTask<T> ExecuteAsync<T>(string key, Func<CancellationToken, ValueTask<T>> action, CancellationToken cancellationToken = default)
        {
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

    private static LogawareTransport Transport(HttpMessageHandler handler, FakeLimiter limiter, (CountingBreaker? Breaker, TimeSpan? Timeout, ILogger? Log) options = default) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://stub.invalid") }, options.Timeout ?? TimeSpan.FromSeconds(5), options.Breaker)
        {
            RateLimiter = limiter,
            RateLimitPause = limiter,
            Time = new ControlledTimeProvider(Now),
            Logger = options.Log ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
        };

    private static StubHandler TooMany(Action<HttpResponseMessage>? headers = null) =>
        new((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            headers?.Invoke(response);
            return Task.FromResult(response);
        });

    [Theory]
    [InlineData("LGW-LO-01")]
    [InlineData("LGW-CLI-01")]
    [InlineData("LGW-PRO-01")]
    [InlineData("LGW-ORT-06")]
    public async Task Las_llamadas_de_LOGAWARE_piden_turno_al_limitador_con_la_clave_del_adaptador(string code)
    {
        var limiter = new FakeLimiter();
        var call = new LogawareCall(AdapterCode.Parse(code), Kit.Adapter, HttpMethod.Post, new Uri("http://stub.invalid/x"));

        await Transport(StubHandler.Json(HttpStatusCode.OK, "{}"), limiter).SendAsync(call, new LogawareRequest("{}"), Cancel);

        limiter.Asked.Should().Equal(Kit.Adapter.Value);
    }

    [Fact]
    public async Task Esperar_el_turno_no_es_muestra_del_circuito_y_la_llamada_solo_sale_cuando_toca()
    {
        var release = new TaskCompletionSource();
        var limiter = new FakeLimiter(() => release.Task);
        var breaker = new CountingBreaker();
        var handler = StubHandler.Json(HttpStatusCode.OK, "{}");

        var pending = Transport(handler, limiter, (breaker, null, null)).SendAsync(Order, new LogawareRequest("{}"), Cancel);
        await Task.Delay(50, Cancel);

        pending.IsCompleted.Should().BeFalse();
        breaker.Samples.Should().Be(0, "mientras espera su turno la llamada no es muestra del circuito");
        handler.Calls.Should().Be(0);
        release.SetResult();
        (await pending).Status.Should().Be(200);
        breaker.Samples.Should().Be(1);
        breaker.Failures.Should().Be(0);
    }

    [Fact]
    public async Task La_espera_del_limitador_no_consume_el_plazo_de_la_llamada()
    {
        var limiter = new FakeLimiter(() => Task.Delay(400, Cancel));
        var handler = StubHandler.Json(HttpStatusCode.OK, "{}");

        var reply = await Transport(handler, limiter, (null, TimeSpan.FromMilliseconds(150), null)).SendAsync(Order, new LogawareRequest("{}"), Cancel);

        reply.Status.Should().Be(200, "el plazo de 150 ms corre desde que la llamada sale, no desde que pidió turno (esperó 400 ms)");
    }

    [Fact]
    public async Task Agotar_el_tope_de_espera_es_indisponibilidad_transitoria_que_no_toca_el_circuito_ni_llama()
    {
        var limiter = new FakeLimiter(() => throw new RateLimitWaitExceededException(Kit.Adapter.Value, TimeSpan.FromSeconds(30)));
        var breaker = new CountingBreaker();
        var handler = StubHandler.Json(HttpStatusCode.OK, "{}");
        var log = new ListLogger();

        var act = () => Transport(handler, limiter, (breaker, null, log)).SendAsync(Order, new LogawareRequest("{}"), Cancel);

        var error = (await act.Should().ThrowAsync<LogawareUnavailableException>()).Which;
        error.InnerException.Should().BeOfType<RateLimitWaitExceededException>();
        error.Message.Should().Contain("LGW-ORT-06").And.Contain("tope de espera");
        new LogawareErrorClassifier().Classify(error).Should().Be(ErrorClass.Unavailable, "reintento en sitio, D-008");
        breaker.Samples.Should().Be(0);
        breaker.Failures.Should().Be(0);
        handler.Calls.Should().Be(0);
        log.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning).Which.Message.Should().Contain("LGW-ORT-06").And.Contain("agotó el tope");
    }

    [Fact]
    public async Task Un_429_con_Retry_After_en_segundos_pausa_el_limitador_y_sigue_siendo_fallo_del_circuito()
    {
        var limiter = new FakeLimiter();
        var breaker = new CountingBreaker();
        var handler = TooMany(r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(12)));
        var log = new ListLogger();

        var reply = await Transport(handler, limiter, (breaker, null, log)).SendAsync(Order, new LogawareRequest("{}"), Cancel);

        reply.Status.Should().Be(429);
        reply.RetryAfter.Should().Be(TimeSpan.FromSeconds(12));
        limiter.Pauses.Should().Equal(TimeSpan.FromSeconds(12));
        breaker.Failures.Should().Be(1, "D-026: el 429 cuenta como indisponibilidad");
        log.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning && e.Message.Contains("429") && e.Message.Contains("Retry-After"));
    }

    [Fact]
    public async Task Un_429_con_Retry_After_como_fecha_pausa_hasta_esa_hora()
    {
        var limiter = new FakeLimiter();
        var handler = TooMany(r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(Now.AddSeconds(45)));

        var reply = await Transport(handler, limiter).SendAsync(Order, new LogawareRequest("{}"), Cancel);

        reply.RetryAfter.Should().Be(TimeSpan.FromSeconds(45));
        limiter.Pauses.Should().Equal(TimeSpan.FromSeconds(45));
    }

    [Fact]
    public async Task Un_Retry_After_con_fecha_pasada_es_pausa_de_cero()
    {
        var limiter = new FakeLimiter();
        var handler = TooMany(r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(Now.AddSeconds(-30)));

        await Transport(handler, limiter).SendAsync(Order, new LogawareRequest("{}"), Cancel);

        limiter.Pauses.Should().Equal(TimeSpan.Zero);
    }

    [Fact]
    public async Task Un_429_sin_Retry_After_o_con_valor_invalido_usa_la_pausa_por_omision()
    {
        var withoutHeader = new FakeLimiter();
        await Transport(TooMany(), withoutHeader).SendAsync(Order, new LogawareRequest("{}"), Cancel);
        var invalid = new FakeLimiter();
        await Transport(TooMany(r => r.Headers.TryAddWithoutValidation("Retry-After", "pronto")), invalid).SendAsync(Order, new LogawareRequest("{}"), Cancel);

        withoutHeader.Pauses.Should().Equal((TimeSpan?)null);
        invalid.Pauses.Should().Equal((TimeSpan?)null);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Solo_el_429_pausa_el_limitador(HttpStatusCode status)
    {
        var limiter = new FakeLimiter();
        var handler = new StubHandler((_, _) =>
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(9));
            return Task.FromResult(response);
        });

        await Transport(handler, limiter).SendAsync(Order, new LogawareRequest("{}"), Cancel);

        limiter.Pauses.Should().BeEmpty();
    }

    [Fact]
    public async Task Sin_limitador_el_transporte_no_cambia()
    {
        var transport = new LogawareTransport(new HttpClient(TooMany()) { BaseAddress = new Uri("http://stub.invalid") }, TimeSpan.FromSeconds(5));

        var reply = await transport.SendAsync(Order, new LogawareRequest("{}"), Cancel);

        reply.Status.Should().Be(429);
    }

    [Fact]
    public async Task Un_limitador_real_espera_a_los_llamadores_y_el_transporte_los_deja_pasar_al_ritmo_del_limite()
    {
        var limiter = new KeyedCallRateLimiter(new StaticOptionsMonitor<CallRateLimiterOptions>(new() { PermitsPerSecond = 50, Burst = 1, MaxWait = TimeSpan.FromSeconds(10) }));
        var handler = StubHandler.Json(HttpStatusCode.OK, "{}");
        var transport = new LogawareTransport(new HttpClient(handler) { BaseAddress = new Uri("http://stub.invalid") }, TimeSpan.FromSeconds(5)) { RateLimiter = limiter, RateLimitPause = limiter };
        var started = System.Diagnostics.Stopwatch.GetTimestamp();

        var replies = await Task.WhenAll(Enumerable.Range(0, 11).Select(_ => transport.SendAsync(Order, new LogawareRequest("{}"), Cancel)));

        replies.Should().OnlyContain(r => r.Status == 200);
        handler.Calls.Should().Be(11);
        System.Diagnostics.Stopwatch.GetElapsedTime(started).Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(190), "11 llamadas a 50 por segundo con ráfaga 1 tardan 10 intervalos de 20 ms");
    }

    private sealed record Entry(LogLevel Level, string Message);

    private sealed class ListLogger : ILogger
    {
        public List<Entry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add(new Entry(logLevel, formatter(state, exception)));
    }
}
