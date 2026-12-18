namespace Unimar.Xms.Adapters.Lgw;

/// <summary>
/// Arma las URL absolutas de LOGAWARE a partir de la configuración ya validada. Las rutas de la API se resuelven
/// <b>dentro</b> de la URL base, conservando su prefijo (<c>https://…/test-api</c> + <c>/api/Client/Client-01</c> =
/// <c>https://…/test-api/api/Client/Client-01</c>); con <c>HttpClient.BaseAddress</c> y una ruta que empieza por <c>/</c>, el
/// prefijo se perdía. El inicio de sesión LO-01 tiene su propia URL absoluta, en otro host.
/// </summary>
public sealed class LogawareRoutes
{
    private readonly Uri _apiBase;

    /// <summary>Crea las rutas; lanza si <c>BaseUrl</c> o <c>LoginUrl</c> no son URL absolutas (la validación de opciones lo evita antes).</summary>
    public LogawareRoutes(LogawareOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        // La URL base termina en barra para que una ruta relativa se resuelva dentro de su prefijo y no lo reemplace.
        var apiBase = new UriBuilder(new Uri(options.BaseUrl, UriKind.Absolute));
        if (!apiBase.Path.EndsWith('/'))
        {
            apiBase.Path += '/';
        }

        _apiBase = apiBase.Uri;
        Login = new Uri(options.LoginUrl, UriKind.Absolute);
    }

    /// <summary>URL absoluta del inicio de sesión LO-01.</summary>
    public Uri Login { get; }

    /// <summary>URL absoluta de una ruta de la API, relativa a la URL base y sin perder su prefijo.</summary>
    public Uri Api(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new Uri(_apiBase, path.TrimStart('/'));
    }
}
