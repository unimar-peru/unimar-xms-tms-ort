using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>Una llamada HTTP a LOGAWARE: su código para la traza, el adaptador que la origina, el método y la URL absoluta.</summary>
/// <param name="Code">Código de la llamada (<c>LGW-LO-01</c>, <c>LGW-CLI-01</c>, <c>LGW-PRO-01</c> o el del adaptador).</param>
/// <param name="Parent">Adaptador que la origina (<c>LGW-ORT-06</c>).</param>
/// <param name="Method">Método HTTP (LO-01 es <c>PUT</c>, CLI-01 y PRO-01 son <c>GET</c>, ORT-06 es <c>POST</c>).</param>
/// <param name="Target">URL absoluta: la arma <see cref="LogawareRoutes"/>, de modo que el prefijo de la URL base se conserva.</param>
public sealed record LogawareCall(AdapterCode Code, AdapterCode Parent, HttpMethod Method, Uri Target)
{
    /// <summary>Método HTTP; nunca nulo.</summary>
    public HttpMethod Method { get; init; } = Method ?? throw new ArgumentNullException(nameof(Method));

    /// <summary>URL absoluta; una relativa se rechaza al construir la llamada.</summary>
    public Uri Target { get; init; } = Target is { IsAbsoluteUri: true }
        ? Target
        : throw new ArgumentException("La URL de una llamada a LOGAWARE debe ser absoluta (la arma LogawareRoutes).", nameof(Target));
}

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

    /// <summary>Comprobación del transportista en la consulta de proveedores PRO-01 (<c>/api/Supplier/Supplier-01</c>).</summary>
    public static readonly AdapterCode Carrier = AdapterCode.Parse("LGW-PRO-01");
}

/// <summary>Una llamada con su cuerpo JSON: lo que el cliente autenticado envía.</summary>
/// <param name="Call">La llamada.</param>
/// <param name="Json">Cuerpo JSON; <c>null</c> si la llamada no lleva cuerpo (PRO-01).</param>
public sealed record LogawareCommand(LogawareCall Call, string? Json);

/// <summary>Lo que se envía en una llamada: el cuerpo JSON y el token de la cabecera <c>Authorization: Bearer</c>.</summary>
/// <param name="Json">Cuerpo JSON; <c>null</c> si la llamada no lleva cuerpo.</param>
/// <param name="BearerToken">Token para la cabecera <c>Authorization</c>; vacío en LO-01.</param>
public sealed record LogawareRequest(string? Json, string? BearerToken = null);

/// <summary>Respuesta HTTP sin interpretar.</summary>
/// <param name="Status">Código HTTP.</param>
/// <param name="Body">Cuerpo como texto; no se escribe en registros.</param>
/// <param name="RetryAfter">Duración pedida por la cabecera <c>Retry-After</c> (segundos o fecha) en un 429; <c>null</c> si no vino o no es válida.</param>
public sealed record RawReply(int Status, string Body, TimeSpan? RetryAfter = null)
{
    /// <summary>Si el código es 2xx.</summary>
    public bool IsSuccess => Status is >= 200 and < 300;
}
