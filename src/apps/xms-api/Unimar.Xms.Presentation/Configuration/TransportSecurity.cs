using Microsoft.AspNetCore.HostFiltering;
using Microsoft.Extensions.Options;

namespace Unimar.Xms.Presentation.Configuration;

/// <summary>
/// ADR-0258 D5: HSTS solo por HTTPS, con rampa. El primer despliegue con TLS de cada entorno sale con
/// <see cref="RampMaxAgeSeconds"/> (300 s, valor por omisión); cuando el entorno lleva una semana sirviendo sin
/// incidentes de certificado, <c>Hsts:MaxAgeSeconds</c> sube hasta <see cref="FinalMaxAgeSeconds"/> (un año). Sin <c>preload</c>.
/// </summary>
public sealed record HstsSettings
{
    public const string SectionName = "Hsts";

    /// <summary>Primer escalón de la rampa: 5 minutos.</summary>
    public const int RampMaxAgeSeconds = 300;

    /// <summary>Último escalón: un año.</summary>
    public const int FinalMaxAgeSeconds = 31_536_000;

    public const string InvalidMessage =
        "Hsts:MaxAgeSeconds debe estar entre 300 (primer despliegue con TLS) y 31536000 (un año), ADR-0258 D5.";

    public int MaxAgeSeconds { get; init; } = RampMaxAgeSeconds;

    public bool IsValid => MaxAgeSeconds is >= RampMaxAgeSeconds and <= FinalMaxAgeSeconds;
}

/// <summary>
/// ADR-0258 D3: fuera de Development, <c>AllowedHosts</c> nombra los hosts del entorno. Con <c>"*"</c> —o vacío, que
/// ASP.NET Core traduce a <c>"*"</c>— el filtro de hosts queda muerto: el servicio NO arranca y dice qué inyectar.
/// </summary>
public sealed class AllowedHostsValidator(IHostEnvironment environment) : IValidateOptions<HostFilteringOptions>
{
    /// <summary>Clave de configuración del filtro de hosts de ASP.NET Core.</summary>
    public const string AllowedHostsKey = "AllowedHosts";

    public ValidateOptionsResult Validate(string? name, HostFilteringOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (environment.IsDevelopment())
        {
            return ValidateOptionsResult.Success;
        }

        var hosts = options.AllowedHosts
            .Select(host => host.Trim())
            .Where(host => host.Length > 0)
            .ToList();

        return hosts.Count > 0 && !hosts.Contains("*")
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(
                $"{AllowedHostsKey} vale «{string.Join(';', options.AllowedHosts)}» con "
                + $"ASPNETCORE_ENVIRONMENT={environment.EnvironmentName}. Fuera de Development XMS solo atiende los hosts "
                + "declarados (ADR-0258 D3): inyecta AllowedHosts con los nombres públicos del entorno y el de las sondas, "
                + "separados por ';' (p. ej. AllowedHosts=xms.example.com;xms-api.xms.svc). Con «*» o vacío el servicio no arranca.");
    }
}
