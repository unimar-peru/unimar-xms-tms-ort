using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>Una llamada HTTP a LOGAWARE: su código para la traza, el adaptador que la origina y la ruta.</summary>
/// <param name="Code">Código de la llamada (<c>LGW-LO-01</c>, <c>LGW-CLI-01</c>, <c>LGW-PRO-01</c> o el del adaptador).</param>
/// <param name="Parent">Adaptador que la origina (<c>LGW-ORT-06</c>).</param>
/// <param name="Path">Ruta relativa a la URL base.</param>
public sealed record LogawareCall(AdapterCode Code, AdapterCode Parent, string Path);

/// <summary>
/// Códigos de las llamadas internas de LOGAWARE (catálogo de adaptadores): se registran como llamada y no como adaptador, y
/// van en la traza de <c>LGW-ORT-06</c> para poder seguirlas por código exacto o por prefijo.
/// </summary>
public static class LogawareCalls
{
    /// <summary>Inicio de sesión y token.</summary>
    public static readonly AdapterCode Login = AdapterCode.Parse("LGW-LO-01");

    /// <summary>Comprobación del cliente por RUC.</summary>
    public static readonly AdapterCode Customer = AdapterCode.Parse("LGW-CLI-01");

    /// <summary>Comprobación del transportista en la consulta de proveedores PRO-01 (propuesta, B-02).</summary>
    public static readonly AdapterCode Carrier = AdapterCode.Parse("LGW-PRO-01");

    /// <summary>
    /// Si la llamada es una consulta de existencia de un maestro (CLI-01, PRO-01): en ellas un 404 es la respuesta «no existe», no
    /// indisponibilidad.
    /// </summary>
    public static bool IsLookup(AdapterCode code) => code == Customer || code == Carrier;
}

/// <summary>Una llamada con su cuerpo JSON: lo que el cliente autenticado envía.</summary>
/// <param name="Call">La llamada.</param>
/// <param name="Json">Cuerpo JSON.</param>
public sealed record LogawareCommand(LogawareCall Call, string Json);

/// <summary>Lo que se envía en una llamada: el cuerpo JSON y, si va por cabecera, el token.</summary>
/// <param name="Json">Cuerpo JSON.</param>
/// <param name="BearerToken">Token para la cabecera <c>Authorization</c>; vacío si no va por cabecera.</param>
public sealed record LogawareRequest(string Json, string? BearerToken = null);

/// <summary>Respuesta HTTP sin interpretar.</summary>
/// <param name="Status">Código HTTP.</param>
/// <param name="Body">Cuerpo como texto; no se escribe en registros.</param>
/// <param name="RetryAfter">Duración pedida por la cabecera <c>Retry-After</c> (segundos o fecha) en un 429; <c>null</c> si no vino o no es válida.</param>
public sealed record RawReply(int Status, string Body, TimeSpan? RetryAfter = null)
{
    /// <summary>Si el código es 2xx.</summary>
    public bool IsSuccess => Status is >= 200 and < 300;
}
