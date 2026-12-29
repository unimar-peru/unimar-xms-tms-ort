using System.Net;
using System.Text;
using FluentAssertions;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>El cupo de llamadas por hora en el transporte: cuenta todas, sin cupo falla al momento, y lo que no salió se descuenta.</summary>
public sealed class QuotaTransportTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private static readonly LogawareCall Order = Call("LGW-ORT-06");
    private readonly ControlledTimeProvider _time = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
    private readonly CallQuota _quota;

    public QuotaTransportTest() =>
        _quota = new CallQuota(new CallQuotaOptions { Limit = 6, Window = TimeSpan.FromHours(1), PauseWithoutRetryAfter = TimeSpan.FromMinutes(10) }, new CallProfile(5, TimeSpan.Zero), _time);

    private static LogawareCall Call(string code) => new(AdapterCode.Parse(code), Kit.Adapter, HttpMethod.Post, new Uri("http://stub.invalid/x"));

    private LogawareTransport Transport(HttpMessageHandler handler, IKeyedCircuitBreaker? breaker = null, ICallRateLimiter? limiter = null) =>
        new(new HttpClient(handler), TimeSpan.FromSeconds(5), breaker) { Quota = _quota, RateLimiter = limiter, Time = _time };

    private sealed class OpenBreaker : IKeyedCircuitBreaker
    {
        public ValueTask<T> ExecuteAsync<T>(string key, Func<CancellationToken, ValueTask<T>> action, CancellationToken cancellationToken = default) =>
            throw new CircuitOpenException(key, new InvalidOperationException("abierto"));
    }

    private sealed class ExhaustedLimiter : ICallRateLimiter
    {
        public ValueTask WaitForTurnAsync(string key, CancellationToken cancellationToken = default) =>
            throw new RateLimitWaitExceededException(key, TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Las_cuatro_llamadas_y_los_reintentos_gastan_el_mismo_cupo_tambien_si_fallan()
    {
        var transport = Transport(StubHandler.Json(HttpStatusCode.InternalServerError, "{}"));

        foreach (var code in new[] { "LGW-LO-01", "LGW-CLI-01", "LGW-PRO-01", "LGW-ORT-06", "LGW-ORT-06" })
        {
            await transport.SendAsync(Call(code), new LogawareRequest("{}"), Cancel);
        }

        _quota.Used.Should().Be(5);
    }

    [Fact]
    public async Task Sin_cupo_la_llamada_no_sale_falla_al_momento_y_es_indisponibilidad_con_lo_que_falta()
    {
        var handler = StubHandler.Json(HttpStatusCode.OK, "{}");
        var transport = Transport(handler);
        for (var i = 0; i < 6; i++)
        {
            await transport.SendAsync(Order, new LogawareRequest("{}"), Cancel);
        }

        _time.Advance(TimeSpan.FromMinutes(45));

        var error = (await transport.Invoking(t => t.SendAsync(Order, new LogawareRequest("{}"), Cancel)).Should().ThrowAsync<LogawareUnavailableException>()).Which;

        CallQuotaExhaustedException.In(error)!.RetryIn.Should().Be(TimeSpan.FromMinutes(15));
        new LogawareErrorClassifier().Classify(error).Should().Be(ErrorClass.Unavailable);
        handler.Calls.Should().Be(6);
    }

    [Fact]
    public async Task Con_el_circuito_abierto_o_sin_turno_la_llamada_no_salio_y_no_gasta_cupo()
    {
        var handler = StubHandler.Json(HttpStatusCode.OK, "{}");

        await Transport(handler, new OpenBreaker()).Invoking(t => t.SendAsync(Order, new LogawareRequest("{}"), Cancel)).Should().ThrowAsync<CircuitOpenException>();
        await Transport(handler, limiter: new ExhaustedLimiter()).Invoking(t => t.SendAsync(Order, new LogawareRequest("{}"), Cancel)).Should().ThrowAsync<LogawareUnavailableException>();

        _quota.Used.Should().Be(0);
        handler.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData(25, 25)]
    [InlineData(null, 10)]
    public async Task Un_429_cierra_el_cupo_para_todos_aunque_XMS_crea_que_le_queda(int? retryAfterMinutes, int expectedMinutes)
    {
        var handler = new StubHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
            if (retryAfterMinutes is { } minutes)
            {
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(minutes));
            }

            return Task.FromResult(response);
        });

        await Transport(handler).SendAsync(Order, new LogawareRequest("{}"), Cancel);

        _quota.WaitForOrder().Should().Be(TimeSpan.FromMinutes(expectedMinutes));
    }
}
