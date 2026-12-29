using System.Diagnostics.Metrics;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Application.Test.Correlation;

/// <summary>El vigilante de órdenes huérfanas (D-028): detecta, mide y avisa una sola vez; no reprocesa.</summary>
public sealed class StaleOrderTest
{
    // Un código propio de estas pruebas: el indicador es de proceso y otras pruebas no lo tocan.
    private static readonly AdapterCode Adapter = AdapterCode.Parse("ZZZ-TST-77");
    private static readonly DateTimeOffset Since = new(2026, 11, 17, 10, 0, 0, TimeSpan.Zero);

    private sealed class FakeReader(Func<StaleOrderQuery, StaleOrderPage> answer) : IStaleOrderReader
    {
        public List<StaleOrderQuery> Queries { get; } = [];

        public Task<StaleOrderPage> FindAsync(StaleOrderQuery query, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            return Task.FromResult(answer(query));
        }
    }

    private sealed class CapturingLogger : ILogger<StaleOrderSweeper>
    {
        public List<(LogLevel Level, string Message, IReadOnlyDictionary<string, object>? Scope)> Entries { get; } = [];

        private IReadOnlyDictionary<string, object>? _scope;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            _scope = state as IReadOnlyDictionary<string, object>;
            return new Release(this);
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), _scope));

        private sealed class Release(CapturingLogger owner) : IDisposable
        {
            public void Dispose() => owner._scope = null;
        }
    }

    private static StaleOrder Order(string id, long version = 1, AdapterCode? adapter = null) =>
        new(adapter ?? Adapter, OrderId.Create(id).Value, TransactionId.Create("TX-2026-ABCDEFGH").Value, OrderVersion.Create(version).Value, Since);

    private static StaleOrderQuery Query() => new(Adapter, TimeSpan.FromMinutes(15), 50);

    [Fact]
    public async Task Avisa_en_el_registro_con_el_transactionId_y_deja_el_total_en_el_indicador()
    {
        var monitor = new StaleOrderMonitor();
        var logger = new CapturingLogger();
        var sweeper = new StaleOrderSweeper(new FakeReader(_ => new StaleOrderPage(120, [Order("ORD-1"), Order("ORD-2")])), monitor, logger);

        var total = await sweeper.SweepAsync(Query(), CancellationToken.None);

        total.Should().Be(120, "el total cuenta todas, no solo las que traen el tope");
        monitor.TotalOf(Adapter).Should().Be(120);
        logger.Entries.Should().HaveCount(2).And.OnlyContain(e => e.Level == LogLevel.Warning);
        logger.Entries[0].Message.Should().Contain("ORD-1").And.Contain("TX-2026-ABCDEFGH").And.Contain("ZZZ-TST-77");
        logger.Entries[0].Scope.Should().ContainKey(AdapterAttributes.LogTransactionId).And.ContainKey(AdapterAttributes.Code);
    }

    [Fact]
    public async Task Es_idempotente_la_misma_orden_no_repite_el_aviso_y_si_se_resuelve_y_vuelve_se_avisa_otra_vez()
    {
        var monitor = new StaleOrderMonitor();
        var logger = new CapturingLogger();
        var pages = new Queue<StaleOrderPage>([
            new(1, [Order("ORD-1")]),
            new(1, [Order("ORD-1")]),
            StaleOrderPage.Empty,
            new(1, [Order("ORD-1")]),
        ]);
        var sweeper = new StaleOrderSweeper(new FakeReader(_ => pages.Dequeue()), monitor, logger);

        for (var i = 0; i < 4; i++)
        {
            await sweeper.SweepAsync(Query(), CancellationToken.None);
        }

        logger.Entries.Should().HaveCount(2, "se avisó en la 1.ª pasada y otra vez tras resolverse y volver a quedar huérfana");
        monitor.TotalOf(Adapter).Should().Be(1);
    }

    [Fact]
    public async Task Sin_ordenes_huerfanas_el_indicador_baja_a_cero_y_no_avisa()
    {
        var monitor = new StaleOrderMonitor();
        var logger = new CapturingLogger();
        var pages = new Queue<StaleOrderPage>([new(3, [Order("ORD-1")]), StaleOrderPage.Empty]);
        var sweeper = new StaleOrderSweeper(new FakeReader(_ => pages.Dequeue()), monitor, logger);

        await sweeper.SweepAsync(Query(), CancellationToken.None);
        await sweeper.SweepAsync(Query(), CancellationToken.None);

        monitor.TotalOf(Adapter).Should().Be(0);
        logger.Entries.Should().HaveCount(1);
    }

    [Fact]
    public async Task La_consulta_viaja_tal_cual_y_el_indicador_se_publica_con_los_tres_atributos_del_adaptador()
    {
        var monitor = new StaleOrderMonitor();
        var own = AdapterCode.Parse("ZZZ-TST-78"); // propio de esta prueba: los indicadores de otras pruebas también llegan al oyente
        var query = new StaleOrderQuery(own, TimeSpan.FromMinutes(15), 50);
        var reader = new FakeReader(_ => new StaleOrderPage(7, [Order("ORD-9", adapter: own)]));
        var measured = new List<(int Value, Dictionary<string, object?> Tags)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == XmsTelemetry.SourceName && instrument.Name == "xms.orders.stale")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<int>(OnMeasurement);
#pragma warning disable S107 // La forma de MeasurementCallback<T> la impone la BCL: 4 parámetros.
        void OnMeasurement(Instrument instrument, int value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state) =>
            measured.Add((value, tags.ToArray().ToDictionary(t => t.Key, t => t.Value)));
#pragma warning restore S107
        listener.Start();

        await new StaleOrderSweeper(reader, monitor, new CapturingLogger()).SweepAsync(query, CancellationToken.None);
        listener.RecordObservableInstruments();

        reader.Queries.Should().ContainSingle().Which.Should().Be(query);
        var mine = measured.Where(m => Equals(m.Tags[AdapterAttributes.Code], "ZZZ-TST-78")).ToList();
        mine.Should().NotBeEmpty();
        mine[0].Value.Should().Be(7);
        mine[0].Tags.Should().ContainKey(AdapterAttributes.Family).And.ContainKey(AdapterAttributes.System);
    }

    [Fact]
    public void La_configuracion_del_vigilante_tiene_valores_prudentes_y_se_valida_al_arrancar()
    {
        var defaults = new OrphanWatchSettings();
        defaults.Enabled.Should().BeTrue();
        defaults.MaxAge.Should().Be(TimeSpan.FromMinutes(15));
        defaults.Period.Should().Be(TimeSpan.FromMinutes(1));
        defaults.MaxPerSweep.Should().Be(50);
        defaults.Problem().Should().BeNull();

        new OrphanWatchSettings { MaxAge = TimeSpan.Zero }.Problem().Should().Contain("MaxAge");
        new OrphanWatchSettings { Period = TimeSpan.FromMilliseconds(10) }.Problem().Should().Contain("Period");
        new OrphanWatchSettings { MaxPerSweep = 0 }.Problem().Should().Contain("MaxPerSweep");
        new OrphanWatchSettings { MaxPerSweep = 1001 }.Problem().Should().Contain("MaxPerSweep");
        FluentActions.Invoking(() => new AdapterSettingsCatalog(new XmsOptions
        {
            Adapters = { ["ECO-TST-00"] = new AdapterSettings { OrphanWatch = new OrphanWatchSettings { MaxPerSweep = 0 } } },
        })).Should().Throw<InvalidOperationException>().WithMessage("*ECO-TST-00*MaxPerSweep*");
    }

    [Fact]
    public async Task Rechaza_argumentos_nulos()
    {
        var monitor = new StaleOrderMonitor();
        var sweeper = new StaleOrderSweeper(new FakeReader(_ => StaleOrderPage.Empty), monitor, new CapturingLogger());

        FluentActions.Invoking(() => monitor.TotalOf(null!)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => monitor.Update(null!, StaleOrderPage.Empty)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => monitor.Update(Adapter, null!)).Should().Throw<ArgumentNullException>();
        await FluentActions.Awaiting(() => sweeper.SweepAsync(null!, CancellationToken.None)).Should().ThrowAsync<ArgumentNullException>();
    }
}
