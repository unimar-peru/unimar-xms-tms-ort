using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Application.Adapters;

/// <summary>
/// Raíz de la configuración de XMS (<c>Xms</c>). Cada adaptador tiene su sección <c>Xms:Adapters:&lt;CÓDIGO&gt;</c>, con el
/// mismo modelo venga en JSON (por defecto) o en YAML (D-012); un adaptador usa un solo formato.
/// </summary>
public sealed class XmsOptions
{
    /// <summary>Nombre de la sección.</summary>
    public const string SectionName = "Xms";

    /// <summary>
    /// <b>Solo desarrollo y pruebas.</b> Con adaptadores encendidos y sin <c>Messaging:Kafka:BootstrapServers</c> el host NO arranca
    /// (no consumiría ninguna orden y el outbox quedaría <c>Pending</c> con la sonda en verde); con esta bandera arranca igual, inerte, y lo
    /// dice en el registro como advertencia. No es un valor de producción.
    /// </summary>
    public bool AllowInertConsumer { get; set; }

    /// <summary>Configuración por código de adaptador (sin distinguir mayúsculas).</summary>
    public Dictionary<string, AdapterSettings> Adapters { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Retención de los envíos y las anulaciones guardados (G-038).</summary>
    public RetentionSettings Retention { get; set; } = new();
}

/// <summary>
/// Retención de <c>Dispatches</c> y <c>Cancellations</c> (G-038, decisión del propietario del 2026-12-01): se conservan
/// <see cref="MaxAge"/> desde su última actividad y una purga de fondo borra lo vencido cada <see cref="Period"/>. Un envío purgado ya no
/// se puede anular por la vía síncrona (409).
/// </summary>
public sealed class RetentionSettings
{
    /// <summary>Si la purga corre.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Cuánto se conserva desde la última actividad: 90 días.</summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromDays(90);

    /// <summary>Cada cuánto corre la purga: una vez al día.</summary>
    public TimeSpan Period { get; set; } = TimeSpan.FromDays(1);

    /// <summary>El problema de la configuración, o <c>null</c>.</summary>
    public string? Problem()
    {
        if (MaxAge < TimeSpan.FromDays(1))
        {
            return "Retention:MaxAge debe ser de al menos un día.";
        }

        return Period < TimeSpan.FromMinutes(1) ? "Retention:Period debe ser de al menos un minuto." : null;
    }
}

/// <summary>Configuración mínima de un adaptador (Incremento 1; el módulo con interfaz es visión objetivo).</summary>
public sealed class AdapterSettings
{
    /// <summary>Si el adaptador consume. Apagado por omisión: un adaptador solo trabaja si se enciende.</summary>
    public bool Enabled { get; set; }

    /// <summary>Plazo de cada llamada al tercero.</summary>
    public TimeSpan CallTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Tope de tiempo TOTAL de una orden en el adaptador (D-035): una orden hace varias llamadas (en LGW-ORT-06 hasta cuatro) y el
    /// peor caso sería el producto de los máximos de cada una. Vencido, la orden falla como indisponibilidad reintentable. Debe
    /// caber en <c>Messaging:Kafka:HandlerTimeout</c> (D-034). Propuesta: 90 segundos, por medir.
    /// </summary>
    public TimeSpan OrderTimeout { get; set; } = TimeSpan.FromSeconds(90);

    /// <summary>Parámetros del circuit breaker en memoria del adaptador (D-010).</summary>
    public CircuitBreakerSettings CircuitBreaker { get; set; } = new();

    /// <summary>Vigilante de órdenes «en curso» sin resultado (D-028).</summary>
    public OrphanWatchSettings OrphanWatch { get; set; } = new();

    /// <summary>Candado de líder del adaptador: solo el proceso que lo tiene consume (D-036).</summary>
    public LeaderSettings Leader { get; set; } = new();

    /// <summary>Motivo por el que la configuración no es válida (con la clave relativa a la sección), o <c>null</c> si lo es.</summary>
    public string? Problem() => TimeoutProblem() ?? CircuitBreaker.Problem() ?? OrphanWatch.Problem() ?? Leader.Problem();

    private string? TimeoutProblem()
    {
        if (CallTimeout <= TimeSpan.Zero)
        {
            return "CallTimeout debe ser mayor que cero.";
        }

        return OrderTimeout <= TimeSpan.Zero ? "OrderTimeout debe ser mayor que cero." : null;
    }
}

/// <summary>
/// Candado de líder de un adaptador (D-036). El limitador (D-033), el circuit breaker (D-010) y el token de sesión LO-01 (P-04) son por
/// proceso, así que un adaptador consume en UN solo proceso a la vez: el que tiene el candado. Los demás esperan SIN consumir y reintentan
/// cada <see cref="AcquireInterval"/>. Los valores son <b>propuesta, por medir</b>.
/// </summary>
public sealed class LeaderSettings
{
    /// <summary>Cada cuánto reintenta tomar el candado un proceso que espera. Propuesta: 10 s (la conmutación tarda a lo sumo esto más <see cref="TakeoverDelay"/>).</summary>
    public TimeSpan AcquireInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Cada cuánto el líder comprueba que sigue teniendo el candado. Propuesta: 2 s.</summary>
    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Plazo de cada comprobación: si vence, el líder da el candado por perdido y deja de consumir. Propuesta: 2 s.</summary>
    public TimeSpan HeartbeatTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Lo que espera un líder nuevo, con el candado ya tomado, antes de empezar a consumir: lo máximo que tarda un líder anterior en
    /// notar que lo perdió (<see cref="HeartbeatInterval"/> + <see cref="HeartbeatTimeout"/>). Así el nuevo no consume antes de que el
    /// anterior haya parado, salvo la orden que este último tuviera en vuelo.
    /// </summary>
    public TimeSpan TakeoverDelay => HeartbeatInterval + HeartbeatTimeout;

    /// <summary>Motivo por el que la configuración no es válida (con la clave relativa a la sección), o <c>null</c> si lo es.</summary>
    public string? Problem()
    {
        if (AcquireInterval < TimeSpan.FromSeconds(1))
        {
            return "Leader:AcquireInterval debe ser de al menos un segundo.";
        }

        if (HeartbeatInterval < TimeSpan.FromSeconds(1))
        {
            return "Leader:HeartbeatInterval debe ser de al menos un segundo.";
        }

        return HeartbeatTimeout < TimeSpan.FromSeconds(1) ? "Leader:HeartbeatTimeout debe ser de al menos un segundo." : null;
    }
}

/// <summary>
/// Vigilante de órdenes huérfanas de un adaptador (D-028): detecta las órdenes <c>Received</c> más viejas que
/// <see cref="MaxAge"/>, las cuenta en <c>xms.orders.stale</c> y las avisa en el registro. No reprocesa. Los valores son <b>propuesta</b>.
/// </summary>
public sealed class OrphanWatchSettings
{
    /// <summary>Si el vigilante corre para el adaptador.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Antigüedad desde la cual una orden en curso se considera huérfana. Debe superar con holgura el reintento en sitio del
    /// consumidor (3 reintentos con espera creciente) y <c>CallTimeout</c>: una orden sana sale de «en curso» en segundos.
    /// </summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Cada cuánto corre una pasada.</summary>
    public TimeSpan Period { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Tope de órdenes que una pasada trae para avisar en el registro (el indicador cuenta todas).</summary>
    public int MaxPerSweep { get; set; } = 50;

    /// <summary>Motivo por el que la configuración no es válida, o <c>null</c> si lo es.</summary>
    public string? Problem()
    {
        if (MaxAge <= TimeSpan.Zero)
        {
            return "OrphanWatch:MaxAge debe ser mayor que cero.";
        }

        if (Period < TimeSpan.FromSeconds(1))
        {
            return "OrphanWatch:Period debe ser de al menos un segundo.";
        }

        return MaxPerSweep is < 1 or > 1000 ? "OrphanWatch:MaxPerSweep debe estar entre 1 y 1000." : null;
    }
}

/// <summary>Parámetros del circuit breaker de un adaptador (D-010, ADR-XMS-001).</summary>
public sealed class CircuitBreakerSettings
{
    /// <summary>Proporción de fallos que abre el circuito, entre 0 y 1 (excluido 0).</summary>
    public double FailureRatio { get; set; } = 0.5;

    /// <summary>Llamadas mínimas en la ventana antes de poder abrir.</summary>
    public int MinimumThroughput { get; set; } = 5;

    /// <summary>Ventana de muestreo.</summary>
    public TimeSpan SamplingDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Tiempo con el circuito abierto antes de sondear.</summary>
    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Lo mínimo que acepta Polly para la ventana y la pausa (500 ms); un valor menor lanzaría en la primera orden.</summary>
    public static readonly TimeSpan MinimumDuration = TimeSpan.FromMilliseconds(500);

    /// <summary>Motivo por el que la configuración no es válida (con la clave relativa a la sección), o <c>null</c> si lo es.</summary>
    public string? Problem()
    {
        if (!(FailureRatio > 0 && FailureRatio <= 1))
        {
            return "CircuitBreaker:FailureRatio debe ser mayor que 0 y no pasar de 1.";
        }

        if (MinimumThroughput < 2)
        {
            return "CircuitBreaker:MinimumThroughput debe ser de al menos 2.";
        }

        if (SamplingDuration < MinimumDuration)
        {
            return "CircuitBreaker:SamplingDuration debe ser de al menos 500 ms.";
        }

        return BreakDuration < MinimumDuration ? "CircuitBreaker:BreakDuration debe ser de al menos 500 ms." : null;
    }
}

/// <summary>Configuración de los adaptadores ya validada y resuelta por <see cref="AdapterCode"/>.</summary>
public sealed class AdapterSettingsCatalog
{
    /// <summary>Error de una sección de configuración cuyo nombre no es un código de adaptador.</summary>
    public static readonly Error UnknownSection = new("adapter.settings.invalid_code", "La sección Xms:Adapters contiene una clave que no es un código de adaptador.");

    private readonly Dictionary<AdapterCode, AdapterSettings> _byCode = [];

    /// <summary>Valida las claves; una sección con un código malformado es un error de configuración y lanza al arrancar.</summary>
    public AdapterSettingsCatalog(XmsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        AllowInertConsumer = options.AllowInertConsumer;
        foreach (var (key, settings) in options.Adapters)
        {
            var code = AdapterCode.Create(key.ToUpperInvariant());
            if (code.IsFailure)
            {
                throw new InvalidOperationException($"{UnknownSection.Message} Clave: «{key}».");
            }

            if (settings.Problem() is { } problem)
            {
                throw new InvalidOperationException($"Xms:Adapters:{key}:{problem}");
            }

            _byCode[code.Value] = settings;
        }
    }

    /// <summary><c>Xms:AllowInertConsumer</c>: solo desarrollo y pruebas; permite arrancar con adaptadores encendidos y sin Kafka.</summary>
    public bool AllowInertConsumer { get; }

    /// <summary>Los códigos con sección de configuración.</summary>
    public IReadOnlyCollection<AdapterCode> Configured => _byCode.Keys;

    /// <summary>La configuración del adaptador; sin sección, la de omisión (apagado).</summary>
    public AdapterSettings For(AdapterCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return _byCode.TryGetValue(code, out var settings) ? settings : new AdapterSettings();
    }

    /// <summary>Los códigos con el adaptador encendido.</summary>
    public IReadOnlyList<AdapterCode> Enabled() =>
        [.. _byCode.Where(pair => pair.Value.Enabled).Select(pair => pair.Key).OrderBy(code => code.ToString(), StringComparer.Ordinal)];
}
