namespace Unimar.Xms.Presentation.Security;

/// <summary>
/// Verificación del portador de UMS (ADR-0157, unimar_arch#ADR-0308 D5.1): el JWKS de UMS, el emisor y la audiencia propia. Nada de esto es
/// secreto: el material de firma privado vive solo en UMS. Sin interruptor de «autenticación apagada» (D5.7).
/// </summary>
public sealed class ServiceAuthenticationSettings
{
    /// <summary>Sección de configuración.</summary>
    public const string SectionName = "Authentication";

    /// <summary>Audiencia del cliente web de UMS: jamás es válida como audiencia de una API.</summary>
    public const string ForbiddenAudience = "ums-web-app";

    /// <summary>Emisor esperado (<c>iss</c>).</summary>
    public string Issuer { get; set; } = string.Empty;

    /// <summary>Audiencias que acepta xms-api; lista cerrada, sin comodines.</summary>
    public string[] Audiences { get; set; } = [];

    /// <summary>Dónde y cada cuánto se lee el JWKS.</summary>
    public JwksSettings Jwks { get; set; } = new();

    /// <summary>El problema de la configuración, o <c>null</c> si es válida.</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(Issuer))
        {
            return $"Falta '{SectionName}:Issuer'.";
        }

        if (Audiences.Length == 0 || Audiences.Any(a => string.IsNullOrWhiteSpace(a) || a.Contains('*', StringComparison.Ordinal)))
        {
            return $"'{SectionName}:Audiences' falta, tiene un valor vacío o un comodín.";
        }

        if (Audiences.Any(a => string.Equals(a.Trim(), ForbiddenAudience, StringComparison.OrdinalIgnoreCase)))
        {
            return $"'{SectionName}:Audiences' no puede contener '{ForbiddenAudience}'.";
        }

        if (Jwks.TimeoutSeconds <= 0)
        {
            return $"'{SectionName}:Jwks:TimeoutSeconds' debe ser mayor que cero.";
        }

        return Uri.TryCreate(Jwks.Url, UriKind.Absolute, out _) ? null : $"'{SectionName}:Jwks:Url' debe ser una URL absoluta.";
    }
}

/// <summary>Dónde y cada cuánto se lee el JWKS de UMS.</summary>
public sealed class JwksSettings
{
    /// <summary>URL del JWK Set de UMS (<c>/.well-known/jwks.json</c>).</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Vida de la copia en memoria (ADR-0157 §4.4).</summary>
    public int CacheMinutes { get; set; } = 60;

    /// <summary>Mínimo entre dos lecturas forzadas por un <c>kid</c> desconocido (ADR-0157 §4.4). 0 solo en pruebas.</summary>
    public int MinRefreshMinutes { get; set; } = 5;

    /// <summary>Plazo de cada lectura del JWKS (ADR-0011).</summary>
    public int TimeoutSeconds { get; set; } = 5;
}

/// <summary>
/// Quién puede llamar a las rutas de servicio de XMS (unimar_arch#ADR-0308 D5.2): el sistema propio que debe traer el token
/// (<c>sys_suite</c>) y los clientes (<c>azp</c>) admitidos. Lista vacía = nadie (fail-closed); quitar un cliente corta al instante (D7.3).
/// </summary>
public sealed class ServiceClientsSettings
{
    /// <summary>Sección de configuración.</summary>
    public const string SectionName = "Authorization";

    /// <summary>El sistema de XMS en el catálogo de la suite.</summary>
    public string SystemSuite { get; set; } = "XMS";

    /// <summary>Clientes de servicio admitidos (<c>azp</c>).</summary>
    public string[] ServiceClients { get; set; } = [];
}
