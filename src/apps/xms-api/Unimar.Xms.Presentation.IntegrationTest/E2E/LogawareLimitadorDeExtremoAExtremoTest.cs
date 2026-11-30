using System.Diagnostics.Metrics;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Presentation.IntegrationTest.E2E;

/// <summary>
/// El limitador de llamadas a LOGAWARE (D-033) de extremo a extremo, con Kafka y SQL Server REALES, el host completo y el simulador, que
/// mide el ritmo con que le llaman (reloj real): una ráfaga de órdenes no supera el límite configurado y un 429 con <c>Retry-After</c>
/// pausa a todos los llamadores y el flujo se recupera. Sin Docker, cada prueba se salta con el motivo.
/// </summary>
[Collection(LogawareBrokerCollection.Name)]
public sealed class LogawareLimitadorDeExtremoAExtremoTest(LogawareBrokerEnvironment broker)
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private void Require() => Assert.SkipUnless(broker.IsAvailable, broker.UnavailableReason);

    private TimeSpan LastArrival() => broker.Simulator.State.Arrivals.LastOrDefault()?.At ?? TimeSpan.Zero;

    private async Task WaitUntilAcceptedAsync(IReadOnlyCollection<string> orders)
    {
        var deadline = DateTime.UtcNow + BrokerEnvironment.Patience;
        while (true)
        {
            await using var db = broker.CreateContext();
            var accepted = (await db.Correlations.AsNoTracking().Where(c => c.Status == CorrelationStatus.Accepted).ToListAsync(Cancel))
                .Count(c => orders.Contains(c.OrderId.Value));
            if (accepted == orders.Count)
            {
                return;
            }

            DateTime.UtcNow.Should().BeBefore(deadline, $"las {orders.Count} órdenes deben terminar aceptadas (van {accepted})");
            await Task.Delay(100, Cancel);
        }
    }

    /// <summary>Suma lo que publica el limitador para <c>LGW-ORT-06</c> mientras vive.</summary>
    private sealed class LimiterMetrics : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly Dictionary<string, double> _sums = [];

#pragma warning disable S107 // La forma de MeasurementCallback<T> la impone la BCL: 4 parámetros.
        public LimiterMetrics()
        {
            _listener.InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Name == ResilienceMetrics.MeterName && instrument.Name.StartsWith("unimar.resilience.ratelimit.", StringComparison.Ordinal))
                {
                    l.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<long>((i, v, t, _) => Add(i.Name, v, t));
            _listener.SetMeasurementEventCallback<double>((i, v, t, _) => Add(i.Name, v, t));
            _listener.Start();
        }
#pragma warning restore S107

        public double Sum(string name)
        {
            lock (_sums)
            {
                return _sums.GetValueOrDefault(name);
            }
        }

        public void Dispose() => _listener.Dispose();

        private void Add(string name, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            if (!tags.ToArray().Any(t => t.Key == ResilienceMetrics.KeyTag && Equals(t.Value, "LGW-ORT-06")))
            {
                return;
            }

            lock (_sums)
            {
                _sums[name] = _sums.GetValueOrDefault(name) + value;
            }
        }
    }

    [Fact]
    public async Task Una_rafaga_de_sesenta_ordenes_de_SIL_no_supera_el_limite_medido_en_el_simulador_y_todas_se_aceptan()
    {
        Require();
        await Task.Delay(TimeSpan.FromMilliseconds(1500), Cancel);
        using var metrics = new LimiterMetrics();
        var since = LastArrival();
        var orders = Enumerable.Range(0, 60).Select(_ => LogawareSeeds.NewOrderId()).ToList();
        var started = DateTime.UtcNow;
        await broker.PublishBurstAsync(orders.Select(order => LogawareSeeds.Issued(order, LogawareSeeds.Erp("ACC"), 1)));

        await WaitUntilAcceptedAsync(orders);

        var state = broker.Simulator.State;
        state.Arrivals.Count(a => a.At > since && a.Path == LogawareSimulatorApp.TransportOrderPath).Should().BeGreaterThanOrEqualTo(60, "cada orden llegó a ORT-06");
        var allowed = LogawareHostFactory.RateLimitBurst + LogawareHostFactory.RateLimitPerSecond;
        state.MostArrivalsIn(Second, since: since).Should().BeLessThanOrEqualTo(allowed + 2, "ráfaga + ritmo en un segundo (más 2 por la dispersión del reloj de red)");
        state.MostArrivalsIn(TimeSpan.FromSeconds(0.25), since: since).Should().BeLessThanOrEqualTo(LogawareHostFactory.RateLimitBurst + 3 + 2, "en un cuarto de segundo, ráfaga + 2,5 fichas (más dispersión)");
        (DateTime.UtcNow - started).Should().BeGreaterThan(TimeSpan.FromSeconds(4.5), "sesenta llamadas a 10 por segundo con ráfaga 3 no caben en menos de ~5,7 s: las órdenes esperaron su turno");
        metrics.Sum(ResilienceMetrics.RateLimitWaitedName).Should().BeGreaterThan(0, "hubo llamadas que esperaron");
        metrics.Sum(ResilienceMetrics.RateLimitExhaustedName).Should().Be(0, "ninguna espera agotó el tope");
        metrics.Sum(ResilienceMetrics.RateLimitPausedName).Should().Be(0);
    }

    [Fact]
    public async Task Un_429_con_Retry_After_pausa_a_todos_los_llamadores_y_el_flujo_se_recupera_sin_perder_ni_duplicar()
    {
        Require();
        await Task.Delay(TimeSpan.FromMilliseconds(1500), Cancel);
        using var metrics = new LimiterMetrics();
        var limitedBefore = broker.Simulator.State.RateLimitedAt.Count;
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("429");
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1));
        var deadline = DateTime.UtcNow + BrokerEnvironment.Patience;
        while (broker.Simulator.State.RateLimitedAt.Count == limitedBefore)
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "LOGAWARE debió responder el 429");
            await Task.Delay(20, Cancel);
        }

        var at429 = broker.Simulator.State.RateLimitedAt[limitedBefore];
        var duringPause = Enumerable.Range(0, 5).Select(_ => LogawareSeeds.NewOrderId()).ToList();
        foreach (var other in duringPause)
        {
            await broker.PublishAsync(LogawareSeeds.Issued(other, LogawareSeeds.Erp("ACC"), 1));
        }

        await WaitUntilAcceptedAsync([order, .. duringPause]);

        var state = broker.Simulator.State;
        state.CallsOf(erp).Should().Be(2, "primero el 429 y, tras la pausa, el reintento en sitio");
        state.Find(erp)!.Submissions.Should().Be(1, "el 429 no creó la orden: una sola en LOGAWARE");
        var pause = TimeSpan.FromSeconds(2);
        var afterInFlight = state.Arrivals.Where(a => a.At > at429 + TimeSpan.FromMilliseconds(300)).ToList();
        afterInFlight.Should().NotBeEmpty("el flujo se recupera");
        afterInFlight.Min(a => a.At).Should().BeGreaterThanOrEqualTo(at429 + pause - TimeSpan.FromMilliseconds(150), "ninguna llamada llegó a LOGAWARE mientras duraba el Retry-After");
        metrics.Sum(ResilienceMetrics.RateLimitPausedName).Should().BeGreaterThanOrEqualTo(1, "el limitador se pausó por el 429");
        metrics.Sum(ResilienceMetrics.RateLimitExhaustedName).Should().Be(0, "la pausa (2 s) cabe en el tope de espera (30 s)");
    }
}
