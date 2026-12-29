namespace Unimar.Xms.Simulators.Logaware;

/// <summary>
/// Cómo responde ORT-06, elegido por el <c>erpCodigo</c> del mensaje (<c>SIM-&lt;ESCENARIO&gt;-...</c>); sin prefijo, la orden se
/// acepta. Es determinista para que las pruebas y las semillas ejerzan cada caso sin canal de control aparte.
/// </summary>
public enum Scenario
{
    /// <summary>Acepta con n.° de ORT.</summary>
    Accept = 0,

    /// <summary>HTTP 200 con <c>isSuccess</c> falso y errores de negocio en <c>errors</c>.</summary>
    Reject = 1,

    /// <summary>Rechaza el cambio o la anulación: la orden ya está planificada.</summary>
    Planned = 2,

    /// <summary>Siempre 401.</summary>
    Unauthorized = 3,

    /// <summary>Siempre HTTP 500.</summary>
    ServerError = 4,

    /// <summary>HTTP 500 la primera vez y acepta después (falla técnica que se recupera).</summary>
    ServerErrorOnce = 5,

    /// <summary>No responde dentro del plazo.</summary>
    Timeout = 6,

    /// <summary>Responde bien, pero tarde.</summary>
    Late = 7,

    /// <summary>Acepta sin devolver el n.° de ORT (B-15).</summary>
    AcceptWithoutNumber = 8,

    /// <summary>HTTP 200 con un cuerpo que no es JSON.</summary>
    Garbage = 9,

    /// <summary>HTTP 429 con <c>Retry-After</c> la primera vez y acepta después (el límite de LOGAWARE se excedió y se recupera).</summary>
    RateLimited = 10,
}

/// <summary>Resuelve el escenario de un <c>erpCodigo</c>.</summary>
public static class Scenarios
{
    private static readonly Dictionary<string, Scenario> ByName = new(StringComparer.Ordinal)
    {
        ["REJECT"] = Scenario.Reject,
        ["PLANNED"] = Scenario.Planned,
        ["401"] = Scenario.Unauthorized,
        ["500"] = Scenario.ServerError,
        ["500ONCE"] = Scenario.ServerErrorOnce,
        ["TIMEOUT"] = Scenario.Timeout,
        ["LATE"] = Scenario.Late,
        ["NONUM"] = Scenario.AcceptWithoutNumber,
        ["GARBAGE"] = Scenario.Garbage,
        ["429"] = Scenario.RateLimited,
    };

    /// <summary>Escenario del <c>erpCodigo</c>; si no empieza por <c>SIM-</c> o no se conoce, <see cref="Scenario.Accept"/>.</summary>
    public static Scenario Of(string? erpCodigo)
    {
        var parts = (erpCodigo ?? string.Empty).Split('-');
        var known = parts.Length >= 2 && string.Equals(parts[0], "SIM", StringComparison.Ordinal);
        return known && ByName.TryGetValue(parts[1], out var scenario) ? scenario : Scenario.Accept;
    }
}
