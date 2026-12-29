using Microsoft.Extensions.DependencyInjection;
using Unimar.Shells.Net.Resilience;
using Unimar.Shells.Net.Sessions;
using Unimar.Xms.Application.Pipeline;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>
/// Las piezas de LOGAWARE que comparten sus adaptadores, armadas una vez por adaptador: transporte, proveedor de sesión (LO-01),
/// cliente autenticado y comprobación del cliente (CLI-01) y del transportista (PRO-01). Un adaptador nuevo de LOGAWARE las reutiliza sin copiar código.
/// </summary>
public sealed class LogawareConnection : IDisposable
{
    private readonly HttpClient _http;
    private readonly LogawareLoginBindings _bindings;

    private LogawareConnection(HttpClient http, LogawareRuntime runtime, IServiceProvider services)
    {
        _http = http;
        _bindings = services.GetRequiredService<LogawareLoginBindings>();
        Runtime = runtime;
        Transport = new LogawareTransport(http, runtime.CallTimeout, runtime.Breaker)
        {
            RateLimiter = runtime.RateLimiter,
            RateLimitPause = runtime.RateLimitPause,
            Quota = runtime.Quota,
            Time = runtime.Time,
            Logger = runtime.Logger,
        };
        // Una sesión por adaptador, registrada en el contenedor con el código del adaptador como nombre (D-049): el contenedor la
        // crea y la desecha; aquí solo se le entrega el transporte con que iniciar sesión.
        _bindings.Bind(runtime.Adapter.Value, Transport, runtime);
        Sessions = services.GetRequiredService<ISessionTokenProviders>().Get(runtime.Adapter.Value);
        Api = new LogawareApiClient(Transport, Sessions, runtime);
        Customers = new LogawareCustomerDirectory(Api, runtime);
        Carriers = new LogawareCarrierDirectory(Api, runtime);
        Session = new LogawareSession(Sessions);
        Classifier = new LogawareErrorClassifier();
    }

    /// <summary>Configuración y dependencias con que se armó.</summary>
    public LogawareRuntime Runtime { get; }

    /// <summary>Transporte HTTP.</summary>
    public LogawareTransport Transport { get; }

    /// <summary>Proveedor del token de la sesión de LO-01 (shell Sessions).</summary>
    public ISessionTokenProvider Sessions { get; }

    /// <summary>Cliente autenticado con recuperación reactiva.</summary>
    public LogawareApiClient Api { get; }

    /// <summary>Comprobación del cliente (CLI-01).</summary>
    public ICustomerDirectory Customers { get; }

    /// <summary>Comprobación del transportista (PRO-01).</summary>
    public ICarrierDirectory Carriers { get; }

    /// <summary>Puerto «sesión».</summary>
    public IProviderSession Session { get; }

    /// <summary>Puerto «clasificar error».</summary>
    public IErrorClassifier Classifier { get; }

    /// <summary>
    /// Arma la conexión; falla si la configuración es inválida (sin incluir ningún secreto). La sesión de <paramref name="services"/>
    /// con el código del adaptador como nombre (<see cref="LogawareSessionRegistration.AddLogawareSession"/>) es la de esta conexión.
    /// </summary>
    public static LogawareConnection Create(LogawareRuntime runtime, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(services);
        var problems = runtime.Options.Problems();
        if (problems.Count > 0)
        {
            throw new InvalidOperationException($"Configuración inválida de LOGAWARE para {runtime.Adapter}: {string.Join(" ", problems)}");
        }

        // Sin BaseAddress: cada llamada lleva su URL absoluta (LogawareRoutes), que conserva el prefijo de BaseUrl y permite que
        // LO-01 vaya a su propio host. Sin redirecciones: un 307/308 no reenvía el token ni las credenciales a otro host (D-038).
        var handler = runtime.Handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AllowAutoRedirect = false };
        var http = new HttpClient(handler, disposeHandler: runtime.Handler is null)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        return new LogawareConnection(http, runtime, services);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _bindings.Unbind(Runtime.Adapter.Value);
        _http.Dispose();
    }
}
