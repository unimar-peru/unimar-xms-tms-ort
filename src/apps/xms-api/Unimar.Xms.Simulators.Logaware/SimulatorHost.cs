namespace Unimar.Xms.Simulators.Logaware;

/// <summary>Un simulador de LOGAWARE en marcha dentro del proceso de las pruebas, en un puerto libre de la máquina local.</summary>
public sealed class RunningSimulator : IAsyncDisposable
{
    private readonly WebApplication _app;

    internal RunningSimulator(WebApplication app, string baseUrl, SimulatorOptions options)
    {
        _app = app;
        BaseUrl = baseUrl;
        ApiBaseUrl = baseUrl + options.ApiPathBase;
        LoginUrl = baseUrl + LogawareSimulatorApp.LoginPath;
        State = app.Services.GetRequiredService<SimulatorState>();
    }

    /// <summary>URL raíz del simulador, sin barra final: los controles <c>/sim/*</c> cuelgan de ella.</summary>
    public string BaseUrl { get; }

    /// <summary>URL base de las APIs (raíz más el prefijo, como <c>…/test-api</c>): la <c>BaseUrl</c> del adaptador.</summary>
    public string ApiBaseUrl { get; }

    /// <summary>URL absoluta de LO-01: la <c>LoginUrl</c> del adaptador.</summary>
    public string LoginUrl { get; }

    /// <summary>Estado en memoria: inicios de sesión y órdenes recibidas.</summary>
    public SimulatorState State { get; }

    /// <summary>Inicia el simulador con las opciones y el reloj dados, en <c>127.0.0.1</c> y un puerto libre.</summary>
    public static async Task<RunningSimulator> StartAsync(SimulatorOptions options, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var app = LogawareSimulatorApp.Create(options, time ?? TimeProvider.System, $"{Uri.UriSchemeHttp}://127.0.0.1:0");
        await app.StartAsync().ConfigureAwait(false);
        var address = app.Urls.First().TrimEnd('/');
        return new RunningSimulator(app, address, options);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        try
        {
            await _app.StopAsync(grace.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Una petición lenta del escenario TIMEOUT no debe demorar el cierre de las pruebas.
        }

        await _app.DisposeAsync().ConfigureAwait(false);
    }
}
