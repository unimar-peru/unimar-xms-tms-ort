using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Resilience;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>
/// Rutas de las APIs de LOGAWARE, relativas a <see cref="LogawareOptions.BaseUrl"/> (que conserva su prefijo, por ejemplo
/// <c>/test-api</c>). Las de omisión son las del Swagger de LOGAWARE (<c>/test-api/swagger/v1/swagger.json</c>): CLI-01 es
/// <c>GET /api/Client/Client-01</c>, PRO-01 es <c>GET /api/Supplier/Supplier-01</c> y ORT-06 es
/// <c>POST /api/TransportOrder/TransportOrder-06</c>. El inicio de sesión LO-01 no es una ruta de la API: vive en otro host
/// (<see cref="LogawareOptions.LoginUrl"/>).
/// </summary>
public sealed class LogawareEndpoints
{
    /// <summary>Consulta de clientes CLI-01 (Swagger: <c>GET</c>, cuerpo <c>{"identificador": …}</c>).</summary>
    public string Customer { get; set; } = "/api/Client/Client-01";

    /// <summary>Consulta de proveedores PRO-01, con la que se comprueba el transportista (Swagger: <c>GET</c> sin cuerpo, lista todos).</summary>
    public string Carrier { get; set; } = "/api/Supplier/Supplier-01";

    /// <summary>Orden de transporte ORT-06 (Swagger: <c>POST</c>).</summary>
    public string TransportOrder { get; set; } = "/api/TransportOrder/TransportOrder-06";
}

/// <summary>
/// Credenciales de LO-01 <b>por referencia</b> (S-43): <c>env:NOMBRE</c> o <c>file:/ruta</c>. El valor nunca vive en el
/// archivo de configuración, en el código ni en los registros.
/// </summary>
public sealed class LogawareCredentials
{
    /// <summary>Referencia al usuario de sistema (<c>UserName</c> de LO-01).</summary>
    public string UsernameRef { get; set; } = string.Empty;

    /// <summary>Referencia a la clave de sistema (<c>Password</c> de LO-01).</summary>
    public string PasswordRef { get; set; } = string.Empty;

    /// <summary>
    /// Referencia al código de compañía de LOGAWARE (<c>CompanyCode</c> de LO-01; en el entorno de pruebas de LOGAWARE,
    /// <c>UNITST</c>). No es un secreto, pero depende del entorno y viaja como las demás credenciales: por referencia.
    /// </summary>
    public string CompanyCodeRef { get; set; } = string.Empty;
}

/// <summary>Política de la sesión de LO-01.</summary>
public sealed class LogawareSessionOptions
{
    /// <summary>
    /// Renovación proactiva cuando no se puede leer el vencimiento del token. El token de LO-01 es un JWT que dura 30 minutos
    /// (prueba en vivo del 2026-12-18) y su vencimiento se toma del <c>exp</c>; este valor solo actúa si el <c>exp</c> no se
    /// puede leer. 15 minutos por omisión.
    /// </summary>
    public TimeSpan RenewAfter { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Margen previo al vencimiento del token (el <c>exp</c> del JWT).</summary>
    public TimeSpan ExpiryMargin { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Enfriamiento tras un rechazo de credenciales de LO-01 (HTTP 400, 401 o 403, o 2xx con <c>Successful</c> distinto de
    /// <c>true</c>): durante este plazo no se intenta otro inicio de sesión y las llamadas fallan como indisponibilidad sin salir a
    /// LOGAWARE, para no bloquear la cuenta por intentos fallidos. El umbral de bloqueo de LOGAWARE no está documentado
    /// (pregunta abierta); 15 minutos por omisión es <b>propuesta</b>. Un 5xx o un plazo agotado no lo activan.
    /// </summary>
    public TimeSpan RejectedLoginCooldown { get; set; } = TimeSpan.FromMinutes(15);
}

/// <summary>
/// Configuración común a las llamadas a LOGAWARE de un adaptador (<c>Xms:Adapters:LGW-ORT-06:*</c>, D-012). Un adaptador de
/// LOGAWARE la valida al arrancar solo si está encendido.
/// </summary>
public class LogawareOptions
{
    /// <summary>URL base de la API de LOGAWARE, absoluta y con su prefijo (por ejemplo <c>https://…/test-api</c>).</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// URL absoluta del inicio de sesión LO-01 (<c>PUT</c>). En LOGAWARE vive en otro host que la API
    /// (<c>…/lms-mobile/api/LoginWebAPI</c>); la pone el entorno, nunca un valor por omisión.
    /// </summary>
    public string LoginUrl { get; set; } = string.Empty;

    /// <summary>Rutas de las APIs.</summary>
    public LogawareEndpoints Endpoints { get; set; } = new();

    /// <summary>Referencias a las credenciales de LO-01.</summary>
    public LogawareCredentials Credentials { get; set; } = new();

    /// <summary>Política de la sesión.</summary>
    public LogawareSessionOptions Session { get; set; } = new();

    /// <summary>Vigencia de un RUC ya comprobado en CLI-01 (caché diaria, R-09).</summary>
    public TimeSpan CustomerCacheTtl { get; set; } = TimeSpan.FromHours(24);

    /// <summary>Vigencia del documento de un transportista ya comprobado en PRO-01 (caché diaria, como la del cliente).</summary>
    public TimeSpan CarrierCacheTtl { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Límite de llamadas a LOGAWARE del adaptador (<c>RateLimit</c>, D-033, D-045): lo aplica el limitador de la shell Resilience
    /// (GCRA con espera ordenada, tope <c>MaxWait</c> y pausa por <c>Retry-After</c>). Solo reparte las llamadas seguidas en el tiempo; el límite
    /// que informó LOGAWARE lo cumple <see cref="Quota"/>. Sus valores son propuesta y se ajustan con las métricas <c>unimar.resilience.ratelimit.*</c>.
    /// Los de omisión de la shell (5 por segundo, ráfaga 5, espera 30 s, pausa 30 s y tope 5 min) son los que XMS ya proponía.
    /// </summary>
    public CallRateLimiterOptions RateLimit { get; set; } = new();

    /// <summary>
    /// Cupo de llamadas por hora a LOGAWARE (<c>Quota</c>): 60 en cualquier ventana de 60 minutos, dato del área usuaria del 2026-12-28. No consta si es
    /// por API o en total, así que se cuenta lo más estricto: todas las llamadas del adaptador juntas. La pausa ante un 429 sin <c>Retry-After</c> es de 10
    /// minutos: XMS pierde su cuenta al reiniciar y, si LOGAWARE ya la tenía llena, con esta pausa la orden llega viva al final de la hora en vez de gastar
    /// sus reintentos en minutos.
    /// </summary>
    public CallQuotaOptions Quota { get; set; } = new() { Limit = 60, Window = TimeSpan.FromHours(1), PauseWithoutRetryAfter = TimeSpan.FromMinutes(10) };

    /// <summary>Los problemas de configuración; vacío si es válida. Nunca incluye valores de credenciales.</summary>
    public virtual IReadOnlyList<string> Problems()
    {
        var problems = AddressProblems();
        problems.AddRange(EndpointProblems());
        problems.AddRange(CredentialProblems());
        problems.AddRange(DurationProblems());
        problems.AddRange(RateLimit.Problems());
        return problems;
    }

    // BaseUrl y LoginUrl válidas cada una y, juntas, del mismo lado: las dos en loopback o las dos remotas.
    private List<string> AddressProblems()
    {
        var problems = new List<string>();
        var baseUrl = UrlProblems("BaseUrl", BaseUrl, out var baseIsLoopback);
        var loginUrl = UrlProblems("LoginUrl", LoginUrl, out var loginIsLoopback);
        problems.AddRange(baseUrl);
        problems.AddRange(loginUrl);
        if (baseUrl.Count == 0 && loginUrl.Count == 0 && baseIsLoopback != loginIsLoopback)
        {
            problems.Add("BaseUrl y LoginUrl deben ser ambas de loopback o ambas remotas: mezclar un simulador local con LOGAWARE real enviaría las credenciales a un host y el token a otro.");
        }

        return problems;
    }

    private List<string> CredentialProblems()
    {
        var problems = new List<string>();
        if (!SecretReference.IsReference(Credentials.UsernameRef) || !SecretReference.IsReference(Credentials.PasswordRef))
        {
            problems.Add("Credentials:UsernameRef y Credentials:PasswordRef deben ser referencias (env:NOMBRE o file:/ruta), nunca el valor.");
        }

        if (!SecretReference.IsReference(Credentials.CompanyCodeRef))
        {
            problems.Add("Credentials:CompanyCodeRef debe ser una referencia (env:NOMBRE o file:/ruta), nunca el valor.");
        }

        return problems;
    }

    private List<string> DurationProblems()
    {
        var problems = new List<string>();
        if (Session.RenewAfter <= TimeSpan.Zero || CustomerCacheTtl <= TimeSpan.Zero || CarrierCacheTtl <= TimeSpan.Zero)
        {
            problems.Add("Session:RenewAfter, CustomerCacheTtl y CarrierCacheTtl deben ser positivos.");
        }

        if (Session.RejectedLoginCooldown <= TimeSpan.Zero)
        {
            problems.Add("Session:RejectedLoginCooldown debe ser positivo: sin enfriamiento, un rechazo de credenciales se reintentaría hasta bloquear la cuenta.");
        }

        if (Session.ExpiryMargin < TimeSpan.Zero)
        {
            problems.Add("Session:ExpiryMargin no puede ser negativo.");
        }

        return problems;
    }

    /// <summary>
    /// <c>https</c> obligatorio: el token y la clave de LO-01 viajan en la llamada. <c>http</c> solo en loopback
    /// (<c>localhost</c>, <c>127.0.0.1</c>, <c>::1</c>, <c>*.localhost</c>), para pruebas y desarrollo. Sin usuario en la URL, sin
    /// consulta y sin fragmento: lo que viaja va en la cabecera o el cuerpo, nunca en la URL.
    /// </summary>
    private static List<string> UrlProblems(string key, string? url, out bool loopback)
    {
        loopback = false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return [$"{key} debe ser una URL http o https absoluta."];
        }

        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            return [$"{key} no puede llevar usuario, consulta (?) ni fragmento (#)."];
        }

        loopback = uri.IsLoopback || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
        return uri.Scheme == Uri.UriSchemeHttp && !loopback ? [$"{key} debe ser https (http solo en loopback: localhost, 127.0.0.1, ::1)."] : [];
    }

    /// <summary>
    /// Una ruta absoluta (<c>http://otro-host/…</c>) o con <c>//host</c> haría que la llamada ignorara <c>BaseUrl</c> y mandara el
    /// token a otro host; un segmento <c>..</c> la sacaría del prefijo de <c>BaseUrl</c>.
    /// </summary>
    private List<string> EndpointProblems() =>
    [
        .. new (string Key, string Path)[]
        {
            ("Endpoints:Customer", Endpoints.Customer),
            ("Endpoints:Carrier", Endpoints.Carrier),
            ("Endpoints:TransportOrder", Endpoints.TransportOrder),
        }.Where(endpoint => !IsRelativePath(endpoint.Path)).Select(endpoint => $"{endpoint.Key} debe ser una ruta relativa (empezar por /, sin «://» ni «..»)."),
    ];

    private static bool IsRelativePath(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && path.StartsWith('/')
        && !path.StartsWith("//", StringComparison.Ordinal)
        && !path.Contains("://", StringComparison.Ordinal)
        && !path.Contains("..", StringComparison.Ordinal)
        && !path.Contains('\\', StringComparison.Ordinal);
}
