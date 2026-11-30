using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Infrastructure.Messaging;

namespace Unimar.Xms.Infrastructure.Test.Messaging;

/// <summary>El servicio de fondo del vigilante (D-028): un ciclo por adaptador encendido, que resiste fallos y se detiene limpio.</summary>
public sealed class StaleOrderWatchdogTest
{
    private static readonly AdapterCode Eco = AdapterCode.Parse("ECO-TST-00");
    private static readonly AdapterCode Lgw = AdapterCode.Parse("LGW-ORT-06");

    private sealed class RecordingReader(Func<int, StaleOrderPage>? answer = null) : IStaleOrderReader
    {
        private int _calls;

        public List<StaleOrderQuery> Queries { get; } = [];

        public int Calls => Volatile.Read(ref _calls);

        public Task<StaleOrderPage> FindAsync(StaleOrderQuery query, CancellationToken cancellationToken)
        {
            lock (Queries)
            {
                Queries.Add(query);
            }

            var call = Interlocked.Increment(ref _calls);
            return Task.FromResult(answer?.Invoke(call) ?? StaleOrderPage.Empty);
        }
    }

    private sealed class ErrorLog : ILogger<StaleOrderWatchdog>
    {
        private int _errors;

        public int Errors => Volatile.Read(ref _errors);

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
            {
                Interlocked.Increment(ref _errors);
            }
        }
    }

    private static (StaleOrderWatchdog Watchdog, RecordingReader Reader, ErrorLog Log) Build(
        Dictionary<string, AdapterSettings> adapters, RecordingReader? reader = null)
    {
        reader ??= new RecordingReader();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IStaleOrderReader>(reader);
        services.AddSingleton<StaleOrderMonitor>();
        services.AddScoped<StaleOrderSweeper>();
        var provider = services.BuildServiceProvider();
        var log = new ErrorLog();
        var settings = new AdapterSettingsCatalog(new XmsOptions { Adapters = new Dictionary<string, AdapterSettings>(adapters, StringComparer.OrdinalIgnoreCase) });
        return (new StaleOrderWatchdog(provider.GetRequiredService<IServiceScopeFactory>(), settings, log), reader, log);
    }

    private static AdapterSettings Enabled(OrphanWatchSettings? watch = null) =>
        new() { Enabled = true, OrphanWatch = watch ?? new OrphanWatchSettings { Period = TimeSpan.FromSeconds(1), MaxAge = TimeSpan.FromMinutes(7), MaxPerSweep = 9 } };

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var limit = TimeSpan.FromSeconds(15);
        var started = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && started.Elapsed < limit)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Corre_en_cada_periodo_con_la_configuracion_del_adaptador_y_se_detiene_limpio()
    {
        var (watchdog, reader, _) = Build(new() { ["ECO-TST-00"] = Enabled() });

        await watchdog.StartAsync(TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => reader.Calls >= 2);
        await watchdog.StopAsync(TestContext.Current.CancellationToken);

        reader.Calls.Should().BeGreaterThanOrEqualTo(2);
        reader.Queries.Should().OnlyContain(q => q.Adapter == Eco && q.MaxAge == TimeSpan.FromMinutes(7) && q.Limit == 9);
        var after = reader.Calls;
        await Task.Delay(TimeSpan.FromMilliseconds(1500), TestContext.Current.CancellationToken);
        reader.Calls.Should().Be(after, "detenido el servicio no hay más pasadas");
    }

    [Fact]
    public async Task Solo_vigila_los_adaptadores_encendidos_con_el_vigilante_activo()
    {
        var off = new OrphanWatchSettings { Enabled = false, Period = TimeSpan.FromSeconds(1) };
        var (watchdog, reader, _) = Build(new()
        {
            ["ECO-TST-00"] = Enabled(),
            ["LGW-ORT-06"] = new AdapterSettings { Enabled = false },
            ["ZZZ-TST-01"] = Enabled(off),
        });

        await watchdog.StartAsync(TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => reader.Calls >= 1);
        await watchdog.StopAsync(TestContext.Current.CancellationToken);

        reader.Queries.Should().OnlyContain(q => q.Adapter == Eco);
        reader.Queries.Should().NotContain(q => q.Adapter == Lgw);
    }

    [Fact]
    public async Task Un_fallo_de_la_pasada_se_registra_y_el_ciclo_sigue_sin_tumbar_el_host()
    {
        var reader = new RecordingReader(call => call == 1 ? throw new InvalidOperationException("base caída") : StaleOrderPage.Empty);
        var (watchdog, _, log) = Build(new() { ["ECO-TST-00"] = Enabled() }, reader);

        await watchdog.StartAsync(TestContext.Current.CancellationToken);
        await WaitUntilAsync(() => reader.Calls >= 3);
        await watchdog.StopAsync(TestContext.Current.CancellationToken);

        log.Errors.Should().Be(1);
        reader.Calls.Should().BeGreaterThanOrEqualTo(3, "tras el fallo siguió pasando");
    }

    [Fact]
    public async Task Sin_adaptadores_encendidos_no_hace_nada_y_termina()
    {
        var (watchdog, reader, _) = Build([]);

        await watchdog.StartAsync(TestContext.Current.CancellationToken);
        await watchdog.StopAsync(TestContext.Current.CancellationToken);

        reader.Calls.Should().Be(0);
    }
}
