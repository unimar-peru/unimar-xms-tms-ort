using Unimar.Shells.Net.Resilience;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>Dónde viaja el token en la llamada: el PDF v3 lo lista como campo <c>token</c> y no aclara si va en el cuerpo o en la cabecera (F-001).</summary>
public enum TokenPlacement
{
    /// <summary>Cabecera <c>Authorization: Bearer</c> (propuesta por omisión).</summary>
    AuthorizationHeader = 0,

    /// <summary>Campo <c>token</c> en la raíz del cuerpo JSON.</summary>
    BodyField = 1,
}

/// <summary>
/// Rutas de las APIs de LOGAWARE. Solo la de ORT-06 consta en el PDF v3; las de LO-01, CLI-01 y PRO-01 son <b>propuesta</b> por analogía y
/// se cierran contra el Swagger (B-02), por eso viven en configuración.
/// </summary>
public sealed class LogawareEndpoints
{
    /// <summary>Inicio de sesión LO-01 (propuesta).</summary>
    public string Login { get; set; } = "/api/Login/Login-01";

    /// <summary>Consulta de cliente CLI-01 (propuesta).</summary>
    public string Customer { get; set; } = "/api/Customer/Customer-01";

    /// <summary>Consulta de proveedores PRO-01, con la que se comprueba el transportista (propuesta, B-02).</summary>
    public string Carrier { get; set; } = "/api/Provider/Provider-01";

    /// <summary>Orden de transporte ORT-06 (consta en el PDF v3).</summary>
    public string TransportOrder { get; set; } = "/api/TransportOrder/TransportOrder-06";
}

/// <summary>
/// Credenciales de LO-01 <b>por referencia</b> (S-43): <c>env:NOMBRE</c> o <c>file:/ruta</c>. El valor nunca vive en el
/// archivo de configuración, en el código ni en los registros.
/// </summary>
public sealed class LogawareCredentials
{
    /// <summary>Referencia al usuario de sistema.</summary>
    public string UsernameRef { get; set; } = string.Empty;

    /// <summary>Referencia a la clave de sistema.</summary>
    public string PasswordRef { get; set; } = string.Empty;
}

/// <summary>Política de la sesión de LO-01 (propuesta, por validar con LogAware: SP-XMS-05).</summary>
public sealed class LogawareSessionOptions
{
    /// <summary>Renovación proactiva: el token dura 20 minutos (F-001); se renueva a los 15 por omisión.</summary>
    public TimeSpan RenewAfter { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Margen previo al vencimiento cuando LO-01 informa la hora de expiración.</summary>
    public TimeSpan ExpiryMargin { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Configuración común a las llamadas a LOGAWARE de un adaptador (<c>Xms:Adapters:LGW-ORT-06:*</c>, D-012). Un adaptador de
/// LOGAWARE la valida al arrancar solo si está encendido.
/// </summary>
public class LogawareOptions
{
    /// <summary>URL base de la API de LOGAWARE, absoluta.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Rutas de las APIs.</summary>
    public LogawareEndpoints Endpoints { get; set; } = new();

    /// <summary>Referencias a las credenciales de LO-01.</summary>
    public LogawareCredentials Credentials { get; set; } = new();

    /// <summary>Dónde viaja el token.</summary>
    public TokenPlacement TokenPlacement { get; set; } = TokenPlacement.AuthorizationHeader;

    /// <summary>Política de la sesión.</summary>
    public LogawareSessionOptions Session { get; set; } = new();

    /// <summary>Vigencia de un RUC ya comprobado en CLI-01 (caché diaria, R-09).</summary>
    public TimeSpan CustomerCacheTtl { get; set; } = TimeSpan.FromHours(24);

    /// <summary>Vigencia del documento de un transportista ya comprobado en PRO-01 (caché diaria, como la del cliente).</summary>
    public TimeSpan CarrierCacheTtl { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Límite de llamadas a LOGAWARE del adaptador (<c>RateLimit</c>, D-033, D-045): lo aplica el limitador de la shell Resilience
    /// (GCRA con espera ordenada, tope <c>MaxWait</c> y pausa por <c>Retry-After</c>). <b>Todos los valores son propuesta</b>: LogAware no
    /// ha informado ningún límite (SP-XMS-10, por confirmar con LogAware) y se ajustan con las métricas <c>unimar.resilience.ratelimit.*</c>.
    /// Los de omisión de la shell (5 por segundo, ráfaga 5, espera 30 s, pausa 30 s y tope 5 min) son los que XMS ya proponía.
    /// </summary>
    public CallRateLimiterOptions RateLimit { get; set; } = new();

    /// <summary>Los problemas de configuración; vacío si es válida. Nunca incluye valores de credenciales.</summary>
    public virtual IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        problems.AddRange(BaseUrlProblems());
        problems.AddRange(EndpointProblems());
        if (!SecretReference.IsReference(Credentials.UsernameRef) || !SecretReference.IsReference(Credentials.PasswordRef))
        {
            problems.Add("Credentials:UsernameRef y Credentials:PasswordRef deben ser referencias (env:NOMBRE o file:/ruta), nunca el valor.");
        }

        if (Session.RenewAfter <= TimeSpan.Zero || CustomerCacheTtl <= TimeSpan.Zero || CarrierCacheTtl <= TimeSpan.Zero)
        {
            problems.Add("Session:RenewAfter, CustomerCacheTtl y CarrierCacheTtl deben ser positivos.");
        }

        if (Session.ExpiryMargin < TimeSpan.Zero)
        {
            problems.Add("Session:ExpiryMargin no puede ser negativo.");
        }

        problems.AddRange(RateLimit.Problems());
        return problems;
    }

    /// <summary>
    /// <c>https</c> obligatorio: el token y la clave de LO-01 viajan en la llamada. <c>http</c> solo en loopback
    /// (<c>localhost</c>, <c>127.0.0.1</c>, <c>::1</c>, <c>*.localhost</c>), para pruebas y desarrollo.
    /// </summary>
    private List<string> BaseUrlProblems()
    {
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return ["BaseUrl debe ser una URL http o https absoluta."];
        }

        var loopback = uri.IsLoopback || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
        return uri.Scheme == Uri.UriSchemeHttp && !loopback ? ["BaseUrl debe ser https (http solo en loopback: localhost, 127.0.0.1, ::1)."] : [];
    }

    /// <summary>Una ruta absoluta (<c>http://otro-host/…</c>) o con <c>//host</c> haría que la llamada ignorara <c>BaseUrl</c> y mandara el token a otro host.</summary>
    private List<string> EndpointProblems() =>
    [
        .. new (string Key, string Path)[]
        {
            ("Endpoints:Login", Endpoints.Login),
            ("Endpoints:Customer", Endpoints.Customer),
            ("Endpoints:Carrier", Endpoints.Carrier),
            ("Endpoints:TransportOrder", Endpoints.TransportOrder),
        }.Where(endpoint => !IsRelativePath(endpoint.Path)).Select(endpoint => $"{endpoint.Key} debe ser una ruta relativa (empezar por / y sin «://»)."),
    ];

    private static bool IsRelativePath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && path.StartsWith('/') && !path.StartsWith("//", StringComparison.Ordinal) && !path.Contains("://", StringComparison.Ordinal);
}
