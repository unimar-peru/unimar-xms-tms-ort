namespace Unimar.Xms.Simulators.Logaware;

/// <summary>Cómo avisa el simulador de una sesión inválida: con HTTP 401 o con un mensaje de texto (lo que LOGAWARE hace es una de las cuatro preguntas abiertas).</summary>
public enum AuthFailureStyle
{
    /// <summary>HTTP 401 con un mensaje.</summary>
    Http401 = 0,

    /// <summary>HTTP 200 con <c>resultado</c> falso y un mensaje de token inválido.</summary>
    TextOnly = 1,
}

/// <summary>Parámetros del simulador de LOGAWARE. Las credenciales son solo del simulador y no valen en ningún otro lado.</summary>
public sealed class SimulatorOptions
{
    /// <summary>Usuario que acepta LO-01.</summary>
    public string Username { get; set; } = "simulador";

    /// <summary>Clave que acepta LO-01.</summary>
    public string Password { get; set; } = "simulador";

    /// <summary>Vigencia del token: 20 minutos en LOGAWARE (F-001); se comprime en las pruebas.</summary>
    public TimeSpan TokenLifetime { get; set; } = TimeSpan.FromMinutes(20);

    /// <summary>Si LO-01 informa la hora de expiración (<c>expiraEn</c>, en segundos); LOGAWARE no ha dicho si lo hace.</summary>
    public bool InformExpiry { get; set; }

    /// <summary>Cómo se avisa de una sesión inválida.</summary>
    public AuthFailureStyle AuthFailure { get; set; } = AuthFailureStyle.Http401;

    /// <summary>Espera del escenario <c>TIMEOUT</c>: mayor que el plazo de llamada del adaptador.</summary>
    public TimeSpan TimeoutDelay { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Espera del escenario <c>LATE</c>: responde bien, pero tarde.</summary>
    public TimeSpan LateDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Valor de <c>Retry-After</c> del escenario <c>429</c> (LOGAWARE no ha dicho si lo envía ni en qué forma).</summary>
    public TimeSpan RetryAfter { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Si <c>Retry-After</c> del escenario <c>429</c> viaja como fecha HTTP en vez de segundos.</summary>
    public bool RetryAfterAsDate { get; set; }

    /// <summary>Si el escenario <c>429</c> omite la cabecera <c>Retry-After</c> (la pausa la decide el cliente).</summary>
    public bool OmitRetryAfter { get; set; }

    /// <summary>
    /// Gancho de pruebas: se invoca con el <c>erpCodigo</c> en cuanto ORT-06 recibe la orden y ANTES de responder; permite observar el
    /// estado del llamante (por ejemplo, que no tenga una transacción de base de datos abierta) en el instante exacto de la llamada.
    /// </summary>
    public Func<string, CancellationToken, Task>? OnOrderReceived { get; set; }

    /// <summary>RUC que CLI-01 reconoce.</summary>
    public HashSet<string> KnownCustomers { get; set; } = new(StringComparer.Ordinal) { "20100412447", "20512345671" };

    /// <summary>Documentos de transportista que PRO-01 reconoce como proveedores.</summary>
    public HashSet<string> KnownCarriers { get; set; } = new(StringComparer.Ordinal) { "20512345671", "20601234565" };
}
