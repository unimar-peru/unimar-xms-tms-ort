using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Diagnostics.Tracing;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Infrastructure.IntegrationTest.Support;

namespace Unimar.Xms.Infrastructure.IntegrationTest;

/// <summary>
/// Medición del efecto de las dos transacciones cortas (D-027, D-029) sobre el pool de conexiones, contra SQL Server real y con
/// un tercero lento: muchas órdenes concurrentes, todas dentro de la llamada al mismo tiempo, y un <c>Max Pool Size</c> mucho menor
/// que ellas. Si la llamada retuviera conexión, el pool se agotaría; no debe. Mide el pool de forma directa con los EventCounters de
/// <c>Microsoft.Data.SqlClient</c> (<c>number-of-active-connections</c>) y, además, las transacciones abiertas en el servidor y la
/// métrica propia <c>xms.db.transactions.open</c>.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class CargaDelPoolSqlServerTest(SqlServerFixture fixture)
{
    private const int Orders = 40;
    private const int MaxPoolSize = 4;
    private static readonly TimeSpan ProviderLatency = TimeSpan.FromSeconds(4);

    private void RequireSqlServer() => Assert.SkipUnless(fixture.IsAvailable, fixture.UnavailableReason);

    private string PoolConnectionString(string application) => new SqlConnectionStringBuilder(fixture.ConnectionString)
    {
        MaxPoolSize = MaxPoolSize,
        ConnectTimeout = 5,
        ApplicationName = application,
        Pooling = true,
    }.ConnectionString;

    /// <summary>Escucha los contadores del pool de SqlClient cada segundo y guarda cada muestra de «conexiones activas».</summary>
    private sealed class PoolCounterListener : EventListener
    {
        public ConcurrentQueue<(long At, double Value)> ActiveConnections { get; } = new();

        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (eventSource.Name == "Microsoft.Data.SqlClient.EventSource")
            {
                EnableEvents(eventSource, EventLevel.LogAlways, EventKeywords.All, new Dictionary<string, string?> { ["EventCounterIntervalSec"] = "1" });
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            if (eventData.EventName == "EventCounters"
                && eventData.Payload?.FirstOrDefault() is IDictionary<string, object> counter
                && counter.TryGetValue("Name", out var name) && Equals(name, "number-of-active-connections")
                && counter.TryGetValue("Mean", out var mean))
            {
                ActiveConnections.Enqueue((Stopwatch.GetTimestamp(), Convert.ToDouble(mean, System.Globalization.CultureInfo.InvariantCulture)));
            }
        }
    }

    [Fact]
    public async Task Con_un_pool_de_4_y_40_ordenes_dentro_de_la_llamada_a_la_vez_el_pool_no_se_agota_y_la_llamada_no_retiene_conexion()
    {
        RequireSqlServer();
        const string application = "xms-carga-pool";
        var thirdParty = new FakeThirdParty();
        var load = new LoadState();
        var phases = new ConcurrentDictionary<string, ConcurrentBag<double>>();
        thirdParty.OnCall = async _ =>
        {
            load.EnterCall();
            await Task.Delay(ProviderLatency, TestContext.Current.CancellationToken);
            load.LeaveCall();
        };
        using var poolCounters = new PoolCounterListener();
        using var meters = new MeterListener();
        meters.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == "Unimar.Xms" && instrument.Name is "xms.db.transactions.open" or "xms.order.phase.duration")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        meters.SetMeasurementEventCallback<long>(OnOpen);
        meters.SetMeasurementEventCallback<double>(OnPhase);
#pragma warning disable S107 // La forma de MeasurementCallback<T> la impone la BCL: 4 parámetros.
        void OnOpen(Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state) =>
            load.TransactionsChanged(value);

        void OnPhase(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state) =>
            phases.GetOrAdd((string)tags.ToArray().Single(t => t.Key == "xms.phase").Value!, _ => []).Add(value);
#pragma warning restore S107
        meters.Start();
        using var process = XmsTestProcess.Build(PoolConnectionString(application), thirdParty);
        var orders = Enumerable.Range(0, Orders).Select(i => ($"ORD-{Guid.NewGuid():N}", $"ERP-{Guid.NewGuid():N}"[..20])).ToList();
        var clock = Stopwatch.StartNew();
        var window = SampleWhileAllAreInCallAsync(application, load);

        var deliveries = orders.Select(async o =>
        {
            await using var scope = process.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<OrderProcessor>().ProcessAsync(XmsTestProcess.Request(o.Item1, o.Item2, 1), TestContext.Current.CancellationToken);
        });
        var all = Task.WhenAll(deliveries);
        await FluentActions.Awaiting(() => all).Should().NotThrowAsync("un pool de 4 no se agota aunque 40 órdenes estén dentro de la llamada a la vez");
        clock.Stop();
        var sample = await window;

        load.MaxInCall.Should().Be(Orders, "las 40 órdenes estuvieron dentro de la llamada a la vez, muy por encima del tamaño del pool");
        sample.Reached.Should().BeTrue();
        sample.ServerTransactions.Should().Be(0, "con todas las órdenes dentro de la llamada, SQL Server no ve ninguna transacción de XMS abierta");
        sample.MetricOpen.Should().Be(0, "xms.db.transactions.open vale 0 con todas las órdenes dentro de la llamada");
        load.PeakOpen.Should().BeInRange(1, MaxPoolSize, "las transacciones abiertas a la vez nunca superan lo que el pool permite");
        load.ServerPeak.Should().BeLessThanOrEqualTo(MaxPoolSize, "ni SQL Server vio más transacciones de XMS que conexiones tiene el pool");
        var inWindow = poolCounters.ActiveConnections.Where(c => c.At >= sample.StartedAt + Stopwatch.Frequency / 2 && c.At <= sample.EndedAt).ToList();
        inWindow.Should().NotBeEmpty("SqlClient publicó number-of-active-connections mientras todas las órdenes estaban en la llamada");
        inWindow.Should().OnlyContain(c => c.Value == 0, "el pool no tiene ninguna conexión en uso mientras se llama al tercero");
        poolCounters.ActiveConnections.Max(c => c.Value).Should().BeLessThanOrEqualTo(MaxPoolSize);
        phases["reserve"].Should().HaveCount(Orders);
        phases["close"].Should().HaveCount(Orders);
        phases.Values.SelectMany(v => v).Max().Should().BeLessThan(ProviderLatency.TotalSeconds, "ninguna fase con transacción espera al tercero");
        clock.Elapsed.Should().BeLessThan(ProviderLatency * 2, "las órdenes no se serializan por el pool: tardan lo de una llamada más las dos fases");
        await using var db = fixture.CreateContext();
        var accepted = await db.Correlations.AsNoTracking().Where(c => c.Status == CorrelationStatus.Accepted).ToListAsync(TestContext.Current.CancellationToken);
        accepted.Select(c => c.OrderId.Value).Intersect(orders.Select(o => o.Item1)).Should().HaveCount(Orders, "todas las órdenes terminaron aceptadas");
    }

    [Fact]
    public async Task Control_si_la_llamada_retuviera_una_conexion_con_transaccion_el_mismo_pool_de_4_si_se_agotaria()
    {
        RequireSqlServer();
        var connection = new SqlConnectionStringBuilder(PoolConnectionString("xms-carga-control")) { ConnectTimeout = 2 }.ConnectionString;

        var holders = Enumerable.Range(0, 12).Select(async _ =>
        {
            await using var open = new SqlConnection(connection);
            await open.OpenAsync(TestContext.Current.CancellationToken);
            await using var transaction = (SqlTransaction)await open.BeginTransactionAsync(TestContext.Current.CancellationToken);
            await Task.Delay(TimeSpan.FromSeconds(4), TestContext.Current.CancellationToken);
        }).ToList();

        var failures = 0;
        foreach (var holder in holders)
        {
            try
            {
                await holder;
            }
            catch (InvalidOperationException)
            {
                failures++;
            }
        }

        failures.Should().BeGreaterThan(0, "con la llamada dentro de la transacción, 12 órdenes concurrentes agotan un pool de 4: la prueba de arriba sí detecta el problema");
    }

    private sealed record WindowSample(bool Reached, int ServerTransactions, long MetricOpen, long StartedAt, long EndedAt);

    /// <summary>
    /// Espera a que las 40 órdenes estén dentro de la llamada a la vez y, mientras siguen ahí, mide las transacciones abiertas en
    /// el servidor (por nombre de aplicación) y la métrica propia; informa también el pico visto antes y después de esa ventana.
    /// </summary>
    private async Task<WindowSample> SampleWhileAllAreInCallAsync(string application, LoadState load)
    {
        var token = TestContext.Current.CancellationToken;
        var deadline = Stopwatch.StartNew();
        WindowSample? taken = null;
        while (deadline.Elapsed < TimeSpan.FromSeconds(30))
        {
            if (taken is not null)
            {
                // Dentro de la ventana la sonda NO consulta: su propia conexión se vería en el contador del pool.
                if (load.InCall < Orders)
                {
                    return taken with { EndedAt = Stopwatch.GetTimestamp() };
                }
            }
            else if (load.InCall == Orders)
            {
                // El recuento del servidor y la métrica se toman una sola vez, con las 40 órdenes dentro de la llamada.
                var count = await ServerTransactionsAsync(application, token);
                load.ServerSeen(count);
                taken = load.InCall == Orders ? new WindowSample(true, count, load.OpenNow, Stopwatch.GetTimestamp(), 0) : null;
            }
            else
            {
                load.ServerSeen(await ServerTransactionsAsync(application, token));
            }

            await Task.Delay(50, token);
        }

        return new WindowSample(false, -1, -1, 0, 0);
    }

    private async Task<int> ServerTransactionsAsync(string application, CancellationToken cancellationToken)
    {
        await using var probe = fixture.CreateContext();
        return await probe.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS [Value]
            FROM sys.dm_tran_session_transactions t
            JOIN sys.dm_exec_sessions s ON s.session_id = t.session_id
            WHERE s.program_name = {application}
            """).SingleAsync(cancellationToken);
    }

    /// <summary>Lo que ocurre durante la carga: órdenes dentro de la llamada, transacciones abiertas según la métrica y pico visto en el servidor.</summary>
    private sealed class LoadState
    {
        private int _inCall;
        private int _maxInCall;
        private long _openNow;
        private long _peakOpen;
        private int _serverPeak;

        public int InCall => Volatile.Read(ref _inCall);

        public int MaxInCall => Volatile.Read(ref _maxInCall);

        public long OpenNow => Interlocked.Read(ref _openNow);

        public long PeakOpen => Interlocked.Read(ref _peakOpen);

        public int ServerPeak => Volatile.Read(ref _serverPeak);

        public void EnterCall()
        {
            var now = Interlocked.Increment(ref _inCall);
            int seen;
            do
            {
                seen = Volatile.Read(ref _maxInCall);
            }
            while (now > seen && Interlocked.CompareExchange(ref _maxInCall, now, seen) != seen);
        }

        public void LeaveCall() => Interlocked.Decrement(ref _inCall);

        public void TransactionsChanged(long delta)
        {
            var now = Interlocked.Add(ref _openNow, delta);
            long seen;
            do
            {
                seen = Interlocked.Read(ref _peakOpen);
            }
            while (now > seen && Interlocked.CompareExchange(ref _peakOpen, now, seen) != seen);
        }

        public void ServerSeen(int count)
        {
            int seen;
            do
            {
                seen = Volatile.Read(ref _serverPeak);
            }
            while (count > seen && Interlocked.CompareExchange(ref _serverPeak, count, seen) != seen);
        }
    }
}
