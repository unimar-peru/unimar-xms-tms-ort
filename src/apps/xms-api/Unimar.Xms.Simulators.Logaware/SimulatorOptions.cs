namespace Unimar.Xms.Simulators.Logaware;

/// <summary>Cómo avisa el simulador de una sesión inválida: con HTTP 401 o con un mensaje de texto (lo que LOGAWARE hace es una de las cuatro preguntas abiertas).</summary>
public enum AuthFailureStyle
{
    /// <summary>HTTP 401 sin cuerpo.</summary>
    Http401 = 0,

    /// <summary>HTTP 200 con <c>isSuccess</c> falso y un mensaje de token inválido en <c>errors</c>.</summary>
    TextOnly = 1,
}

/// <summary>Parámetros del simulador de LOGAWARE. Las credenciales son solo del simulador y no valen en ningún otro lado.</summary>
public sealed class SimulatorOptions
{
    /// <summary>Usuario que acepta LO-01 (<c>UserName</c>).</summary>
    public string Username { get; set; } = "simulador";

    /// <summary>Clave que acepta LO-01 (<c>Password</c>).</summary>
    public string Password { get; set; } = "simulador";

    /// <summary>Código de compañía que acepta LO-01 (<c>CompanyCode</c>); el del entorno de pruebas de LOGAWARE.</summary>
    public string CompanyCode { get; set; } = "UNITST";

    /// <summary>
    /// Prefijo de las APIs (como <c>/test-api</c> en LOGAWARE): CLI-01, PRO-01 y ORT-06 cuelgan de él; LO-01, los controles
    /// <c>/sim/*</c> y el UMS de pruebas quedan en la raíz.
    /// </summary>
    public string ApiPathBase { get; set; } = "/test-api";

    /// <summary>Vigencia del token: 30 minutos en LOGAWARE (prueba en vivo del 2026-12-18, <c>exp</c> del JWT); se comprime en las pruebas.</summary>
    public TimeSpan TokenLifetime { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Sin efecto: con el contrato real el vencimiento viaja siempre en el <c>exp</c> del token. Se conserva para no romper a quien lo asigna.</summary>
    public bool InformExpiry { get; set; }

    /// <summary>
    /// Si la aceptación de ORT-06 trae el n.° de ORT en la raíz como <c>ortNumero</c>, que es lo que responde LOGAWARE (prueba en vivo
    /// del 2026-12-22 en UNITST; el Swagger documenta solo <c>{"isSuccess": true}</c>). Que también lo traiga al reenviar o al anular es un
    /// SUPUESTO. Con <c>false</c>, ninguna aceptación lo trae; el escenario <c>NONUM</c> lo omite solo en su orden.
    /// </summary>
    public bool OrtNumberInReply { get; set; } = true;

    /// <summary>
    /// Si la anulación «C» exige la orden completa como el alta. El Swagger declara los mismos 11 obligatorios para todo cuerpo de
    /// ORT-06; que LOGAWARE acepte una anulación solo con la clave, el cliente y el motivo es un SUPUESTO (pregunta abierta). Por
    /// omisión, la anulación es laxa.
    /// </summary>
    public bool CancelRequiresFullOrder { get; set; }

    /// <summary>
    /// Si el alta exige <c>contactoMail</c> aunque el Swagger lo declare opcional, como hizo LOGAWARE en la prueba real del 2026-12-18
    /// (400: «El campo 'Correo de contacto' no tiene un formato válido.»). Por omisión no se exige.
    /// </summary>
    public bool RequireContactMail { get; set; }

    /// <summary>
    /// Inicios de sesión fallidos seguidos tras los que LO-01 bloquea la cuenta (incluso con credenciales válidas) hasta
    /// <c>/sim/reset</c>; 0 desactiva el bloqueo. LOGAWARE bloquea la cuenta por intentos, pero no ha dicho el umbral ni la forma del
    /// aviso: 3 y el texto del bloqueo son SUPUESTO.
    /// </summary>
    public int LockAfterFailedLogins { get; set; } = 3;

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

    /// <summary>
    /// RUC que CLI-01 reconoce: los de las pruebas y el cliente del entorno de pruebas de LOGAWARE (UNITST: 20104420282,
    /// AGROINDUSTRIAS AIB S.A, prueba en vivo del 2026-12-18).
    /// </summary>
    public HashSet<string> KnownCustomers { get; set; } = new(StringComparer.Ordinal) { "20100412447", "20512345671", "20104420282" };

    /// <summary>
    /// Documentos de transportista que PRO-01 reconoce como proveedores: los de las pruebas y los de UNITST (20601258481, N TRANS
    /// S.A.C.; 20609452693, LOGISTICA HERELSA S.A.C.).
    /// </summary>
    public HashSet<string> KnownCarriers { get; set; } = new(StringComparer.Ordinal) { "20512345671", "20601234565", "20601258481", "20609452693" };
}
