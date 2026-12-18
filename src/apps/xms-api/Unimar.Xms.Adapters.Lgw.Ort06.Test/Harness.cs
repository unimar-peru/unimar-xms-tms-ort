using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Adapters.Lgw;
using Unimar.Xms.Application;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

internal sealed class SilentAopLogger : Unimar.Shells.Net.Aop.Aspects.ILogger
{
    public void OnEntry(Unimar.Shells.Net.Aop.IJoinPoint joinPoint, Unimar.Shells.Net.Aop.Aspects.Argument[] arguments, string requestId) { }
    public void OnExit(Unimar.Shells.Net.Aop.IJoinPoint joinPoint, Unimar.Shells.Net.Aop.Aspects.Return @return, string requestId, long duration) { }
    public void OnExit(Unimar.Shells.Net.Aop.IJoinPoint joinPoint, string requestId, long duration) { }
    public void OnExit(Unimar.Shells.Net.Aop.IJoinPoint joinPoint, Unimar.Shells.Net.Aop.Aspects.Return @return, string requestId) { }
    public void OnExit(Unimar.Shells.Net.Aop.IJoinPoint joinPoint, string requestId) { }
    public void OnException(Unimar.Shells.Net.Aop.IJoinPoint joinPoint, string requestId, Exception ex) { }
}

internal sealed class PassThroughBreaker : IKeyedCircuitBreaker
{
    public ValueTask<T> ExecuteAsync<T>(string key, Func<CancellationToken, ValueTask<T>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
}

/// <summary>
/// Circuito de pruebas con la semántica del de producción (shell Resilience sobre Polly, D-010, D-045): cuenta cada ejecución como muestra, solo
/// <see cref="ProviderUnavailableException"/> como fallo y abre al llegar a la muestra mínima con la proporción de fallos
/// igual o mayor al umbral.
/// </summary>
internal sealed class RatioBreaker(CircuitBreakerSettings settings) : IKeyedCircuitBreaker
{
    private int _samples;
    private int _failures;
    private bool _open;

    public async ValueTask<T> ExecuteAsync<T>(string key, Func<CancellationToken, ValueTask<T>> action, CancellationToken cancellationToken = default)
    {
        if (_open)
        {
            throw new CircuitOpenException(key);
        }

        _samples++;
        try
        {
            return await action(cancellationToken);
        }
        catch (ProviderUnavailableException)
        {
            _failures++;
            throw;
        }
        finally
        {
            _open = _samples >= settings.MinimumThroughput && (double)_failures / _samples >= settings.FailureRatio;
        }
    }
}

internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly List<string> _lines = [];

    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_lines)
            {
                return [.. _lines];
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new Capture(this);

    public void Dispose()
    {
    }

    private sealed class Capture(CapturingLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (owner._lines)
            {
                owner._lines.Add($"{logLevel}: {formatter(state, exception)} {exception}");
            }
        }
    }
}

/// <summary>Opciones de armado del banco de pruebas del adaptador contra el simulador.</summary>
internal sealed record HarnessSettings
{
    public Action<SimulatorOptions>? Simulator { get; init; }

    public Action<Ort06Options>? Adapter { get; init; }

    public TimeSpan CallTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Tope de tiempo total de la orden (D-035), medido con el reloj manual del banco.</summary>
    public TimeSpan OrderTimeout { get; init; } = TimeSpan.FromSeconds(90);

    public InMemoryCatalog? Catalog { get; init; }

    /// <summary>Si se indica, el circuito mide la proporción de fallos con estos umbrales (como el de producción); si no, uno que deja pasar todo.</summary>
    public CircuitBreakerSettings? RealBreaker { get; init; }
}

/// <summary>El adaptador LGW-ORT-06 completo (módulo real, tubería real) contra el simulador de LOGAWARE en proceso, con un reloj compartido.</summary>
internal sealed class Harness : IAsyncDisposable
{
    private readonly ServiceProvider _services;

    private Harness(RunningSimulator simulator, ServiceProvider services, OrderPipeline pipeline)
    {
        Simulator = simulator;
        _services = services;
        Pipeline = pipeline;
    }

    public RunningSimulator Simulator { get; }

    public OrderPipeline Pipeline { get; }

    public ManualTimeProvider Time { get; private set; } = null!;

    public CapturingLoggerProvider Logs { get; private set; } = null!;

    public InMemoryCatalog Catalog { get; private set; } = null!;

    public AdapterComponents Components { get; private set; } = null!;

    public static async Task<Harness> StartAsync(HarnessSettings? settings = null)
    {
        settings ??= new HarnessSettings();
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 11, 17, 12, 0, 0, TimeSpan.Zero));
        // Con número en data.numero por omisión: así se ejerce la lectura del número; la aceptación documentada (solo isSuccess) tiene su prueba.
        var simulatorOptions = new SimulatorOptions { TimeoutDelay = TimeSpan.FromSeconds(10), LateDelay = TimeSpan.FromMilliseconds(150), OrtNumberInReply = true };
        settings.Simulator?.Invoke(simulatorOptions);
        var simulator = await RunningSimulator.StartAsync(simulatorOptions, time);
        var options = Samples.Options(o =>
        {
            o.BaseUrl = simulator.ApiBaseUrl;
            o.LoginUrl = simulator.LoginUrl;
            o.Credentials = new LogawareCredentials { UsernameRef = "env:XMS_LGW_USER", PasswordRef = "env:XMS_LGW_PASSWORD", CompanyCodeRef = "env:XMS_LGW_COMPANY" };
            settings.Adapter?.Invoke(o);
        });
        var catalog = settings.Catalog ?? Samples.Catalog();
        var logs = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        services.AddSingleton<TimeProvider>(time);
        services.AddSingleton<ISecretResolver>(new EnvironmentFileSecretResolver(name => name switch { "XMS_LGW_USER" => "simulador", "XMS_LGW_PASSWORD" => "simulador", "XMS_LGW_COMPANY" => "UNITST", _ => null }, _ => null));
        var adapterSettings = new AdapterSettingsCatalog(new XmsOptions
        {
            Adapters = new Dictionary<string, AdapterSettings>(StringComparer.OrdinalIgnoreCase)
            {
                ["LGW-ORT-06"] = new() { Enabled = true, CallTimeout = settings.CallTimeout, OrderTimeout = settings.OrderTimeout, CircuitBreaker = settings.RealBreaker ?? new CircuitBreakerSettings() },
            },
        });
        IKeyedCircuitBreaker breaker = settings.RealBreaker is null ? new PassThroughBreaker() : new RatioBreaker(settings.RealBreaker);
        services.AddSingleton(adapterSettings);
        services.AddSingleton(breaker);
        services.AddLogawareOrt06Adapter(options);
        services.AddSingleton<IEquivalenceCatalog>(catalog);
        services.AddSingleton<ILocationDirectory>(catalog);
        services.AddSingleton<IPartyMappings>(catalog);
        // Los pasos como los resuelve producción (D-044): con el proxy de Aop, para que [StageAspect] marque la etapa del fallo.
        services.AddXmsApplication();
        services.AddKeyedSingleton<Unimar.Shells.Net.Aop.Aspects.ILogger>(typeof(Unimar.Xms.Application.Aop.IXmsLogger), new SilentAopLogger());
        var provider = services.BuildServiceProvider();
        var module = new Ort06AdapterModule();
        var runtime = new AdapterRuntime(new AdapterRegistry(AdapterCatalog.Registrations), [module], provider);
        var pipeline = new OrderPipeline(
            runtime,
            [.. provider.GetServices<IPipelineStep>()],
            [new TelemetryBehavior(), new CircuitBreakerBehavior(breaker)]);
        return new Harness(simulator, provider, pipeline)
        {
            Time = time,
            Logs = logs,
            Catalog = catalog,
            Components = runtime.Resolve(AdapterCatalog.LogawareOrt06).Value.Components,
        };
    }

    public Task<IOrderOutcome> RunAsync(OrderRequest request) => Pipeline.RunAsync(request, TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        await Simulator.DisposeAsync();
        await _services.DisposeAsync();
    }
}
