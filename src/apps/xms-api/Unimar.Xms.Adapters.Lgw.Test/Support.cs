using System.Buffers.Text;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Shells.Net.Sessions;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Adapters.Lgw.Test;

internal static class Kit
{
    public static readonly AdapterCode Adapter = AdapterCode.Parse("LGW-ORT-06");
    public static readonly DateTimeOffset T0 = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);

    /// <summary>LO-01 de las pruebas con manejador falso: remoto, como en LOGAWARE (otro host que la API).</summary>
    public const string RemoteLoginUrl = "https://login.example.com/lms-mobile/api/LoginWebAPI";

    /// <summary>LO-01 de las pruebas en loopback.</summary>
    public const string LoopbackLoginUrl = "http://127.0.0.1:9/lms-mobile/api/LoginWebAPI";

    public static ISecretResolver Secrets(string user = "simulador", string password = "simulador", string company = "UNITST") =>
        new EnvironmentFileSecretResolver(
            name => name switch { "XMS_LGW_USER" => user, "XMS_LGW_PASSWORD" => password, "XMS_LGW_COMPANY" => company, _ => null },
            _ => null);

    /// <summary>
    /// Opciones completas: <paramref name="baseUrl"/> y una <c>LoginUrl</c> del mismo lado (loopback o remota), para que la regla de
    /// coherencia no interfiera con lo que cada prueba ejerce.
    /// </summary>
    public static LogawareOptions Options(string baseUrl, Action<LogawareOptions>? change = null)
    {
        var options = new LogawareOptions
        {
            BaseUrl = baseUrl,
            LoginUrl = IsLoopback(baseUrl) ? LoopbackLoginUrl : RemoteLoginUrl,
            Credentials = new LogawareCredentials { UsernameRef = "env:XMS_LGW_USER", PasswordRef = "env:XMS_LGW_PASSWORD", CompanyCodeRef = "env:XMS_LGW_COMPANY" },
        };
        change?.Invoke(options);
        return options;
    }

    /// <summary>Opciones contra un simulador en marcha: su URL de API (con el prefijo) y su LO-01.</summary>
    public static LogawareOptions Options(RunningSimulator simulator, Action<LogawareOptions>? change = null) =>
        Options(simulator.ApiBaseUrl, o =>
        {
            o.LoginUrl = simulator.LoginUrl;
            change?.Invoke(o);
        });

    private static bool IsLoopback(string url) =>
        !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.IsLoopback || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);

    public static LogawareRuntime Runtime(LogawareOptions options, TimeProvider? time = null, TimeSpan? timeout = null) =>
        new(Adapter, options, timeout ?? TimeSpan.FromSeconds(5)) { Time = time ?? TimeProvider.System, Secrets = Secrets() };

    /// <summary>
    /// Arma la conexión como el host: la sesión se registra en un contenedor con el código del adaptador como nombre. El contenedor
    /// queda vivo con la conexión (las pruebas no desechan sesiones: no tienen recursos no administrados).
    /// </summary>
    public static LogawareConnection Connect(LogawareRuntime runtime)
        => LogawareConnection.Create(runtime, Provider(runtime));

    /// <summary>La sesión del adaptador (opciones por omisión de la shell) para armar un cliente sin conexión completa.</summary>
    public static ISessionTokenProvider Sessions(LogawareTransport transport, LogawareRuntime runtime)
    {
        var provider = Provider(runtime);
        provider.GetRequiredService<LogawareLoginBindings>().Bind(runtime.Adapter.Value, transport, runtime);
        return provider.GetRequiredService<ISessionTokenProviders>().Get(runtime.Adapter.Value);
    }

    /// <summary>La fábrica de credencial de LO-01 con su transporte ya asociado, como la deja el armado de la conexión.</summary>
    public static LogawareAuthenticator Authenticator(LogawareTransport transport, LogawareRuntime runtime)
    {
        var bindings = new LogawareLoginBindings();
        bindings.Bind(runtime.Adapter.Value, transport, runtime);
        return new LogawareAuthenticator(runtime.Adapter.Value, bindings);
    }

    private static ServiceProvider Provider(LogawareRuntime runtime) =>
        new ServiceCollection().AddSingleton(runtime.Time).AddLogawareSession(runtime.Adapter, runtime.Options).BuildServiceProvider();

    public static async Task<(RunningSimulator Simulator, LogawareConnection Connection)> StartAsync(
        SimulatorOptions? simulator = null, Action<LogawareOptions>? change = null)
    {
        var running = await RunningSimulator.StartAsync(simulator ?? new SimulatorOptions(), new ManualTimeProvider(T0));
        return (running, Kit.Connect(Runtime(Options(running, change), time: new ManualTimeProvider(T0))));
    }

    /// <summary>Un JWT de pruebas (firma de relleno) con la carga dada.</summary>
    public static string Jwt(object payload) =>
        $"{Base64Url.EncodeToString(Encoding.UTF8.GetBytes("""{"alg":"HS256","typ":"JWT"}"""))}.{Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload))}.firma";

    /// <summary>Una respuesta de LO-01 aceptada con el token dado, en PascalCase como la real.</summary>
    public static string LoginOk(string token, string? service = null) =>
        JsonSerializer.Serialize(new { Errors = Array.Empty<string>(), Token = token, UserName = "B2BWebAPI", URLService = service, Successful = true });

    /// <summary>El sobre real de las APIs con éxito y la <c>data</c> dada.</summary>
    public static string Envelope(object? data) => JsonSerializer.Serialize(new { errors = Array.Empty<string>(), data, isSuccess = true });
}

/// <summary>Manejador HTTP de pruebas: responde con lo que se le indique y cuenta las llamadas.</summary>
internal sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    private readonly object _gate = new();
    private int _calls;

    /// <summary>Llamadas recibidas; segura ante llamadores concurrentes (antes un <c>Calls++</c> perdía cuentas con 11 llamadores a la vez).</summary>
    public int Calls => Volatile.Read(ref _calls);

    public List<string> Bodies { get; } = [];

    public List<string?> Authorizations { get; } = [];

    public List<HttpMethod> Methods { get; } = [];

    public List<Uri?> Uris { get; } = [];

    /// <summary>Si cada llamada llevó contenido (un cuerpo vacío y la ausencia de cuerpo se distinguen).</summary>
    public List<bool> HadContent { get; } = [];

    public static StubHandler Json(HttpStatusCode status, string body) =>
        new((_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") }));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        lock (_gate)
        {
            _calls++;
            Authorizations.Add(request.Headers.Authorization?.ToString());
            Bodies.Add(body);
            Methods.Add(request.Method);
            Uris.Add(request.RequestUri);
            HadContent.Add(request.Content is not null);
        }

        return await respond(request, cancellationToken);
    }
}
