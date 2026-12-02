using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Unimar.Shells.Net.Security.Jwks;

namespace Unimar.Xms.Presentation.Security;

/// <summary>
/// Autenticación de las rutas de servicio de xms-api con el token de cliente de UMS (unimar_arch#ADR-0308 D5): portador RS256 por el JWKS
/// de UMS con la shell común (<c>Unimar.Shells.Net.Security.Jwks</c>, la misma de SIL y MDM) y, por ruta, la política de servicio.
/// </summary>
public static class ServiceAuthentication
{
    /// <summary>Permiso de la anulación síncrona en el TMS (ADR-0308 D3.3, propuesta).</summary>
    public const string TmsOrderCancelPermission = "tms_order.cancel";

    /// <summary>Política de la anulación: token de servicio con <c>tms_order.cancel</c>.</summary>
    public const string TmsOrderCancelPolicy = "service:tms_order.cancel";

    /// <summary>Cliente HTTP con el plazo corto de la salida al JWKS.</summary>
    public const string JwksHttpClientName = "xms-jwks";

    /// <summary>Registra el portador, el JWKS y la política de servicio; la configuración incoherente no arranca el host.</summary>
    public static IServiceCollection AddXmsServiceAuthentication(this IServiceCollection services, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);
        services.AddOptions<ServiceAuthenticationSettings>()
            .BindConfiguration(ServiceAuthenticationSettings.SectionName)
            .Validate(s => s.Validate() is null, "Configuración de autenticación inválida; ver 'Authentication:*'.")
            .ValidateOnStart();
        services.AddOptions<ServiceClientsSettings>()
            .BindConfiguration(ServiceClientsSettings.SectionName)
            .Validate(s => !string.IsNullOrWhiteSpace(s.SystemSuite), "'Authorization:SystemSuite' no puede ir vacío.")
            .ValidateOnStart();
        services.AddHttpClient(JwksHttpClientName, (sp, client) =>
            client.Timeout = TimeSpan.FromSeconds(sp.GetRequiredService<IOptions<ServiceAuthenticationSettings>>().Value.Jwks.TimeoutSeconds));
        // Se registra con TryAdd: una prueba lo sustituye por un UMS falso y conserva el gestor real del JWKS.
        services.TryAddSingleton<IDocumentRetriever>(sp => new HttpDocumentRetriever(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(JwksHttpClientName))
        {
            RequireHttps = !environment.IsDevelopment(),
        });
        services.AddUmsJwks(sp =>
        {
            var jwks = sp.GetRequiredService<IOptions<ServiceAuthenticationSettings>>().Value.Jwks;
            return new JwksOptions(jwks.Url, TimeSpan.FromMinutes(jwks.CacheMinutes), TimeSpan.FromMinutes(jwks.MinRefreshMinutes));
        });
        services.AddSingleton<IConfigureOptions<JwtBearerOptions>, JwtBearerOptionsSetup>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddSingleton<IAuthorizationHandler, ServiceCallerHandler>();
        services.AddSingleton<CancellationAudit>();
        services.AddAuthorizationBuilder()
            .AddPolicy(TmsOrderCancelPolicy, policy => policy
                .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .AddRequirements(new ServiceCallerRequirement(TmsOrderCancelPermission)));
        return services;
    }
}

/// <summary>Configura JwtBearer con los parámetros comunes de la shell: emisor, audiencia, solo RS256 y 30 s de tolerancia.</summary>
internal sealed class JwtBearerOptionsSetup(IOptions<ServiceAuthenticationSettings> settings, JwksSigningKeyResolver resolver)
    : IConfigureNamedOptions<JwtBearerOptions>
{
    public void Configure(JwtBearerOptions options) => Configure(JwtBearerDefaults.AuthenticationScheme, options);

    public void Configure(string? name, JwtBearerOptions options)
    {
        if (name != JwtBearerDefaults.AuthenticationScheme)
        {
            return;
        }

        UmsBearerValidation.ConfigureBearer(options, new UmsBearerAudience(settings.Value.Issuer, settings.Value.Audiences), resolver);
    }
}

/// <summary>Lo que exige una ruta de servicio (ADR-0308 D5.2): el permiso de la ruta.</summary>
/// <param name="Permission">El permiso que debe traer <c>scope</c>.</param>
public sealed record ServiceCallerRequirement(string Permission) : IAuthorizationRequirement;

/// <summary>
/// La política de ruta de servicio, fail-closed (ADR-0308 D5.2 y D5.3): el token NO lleva <c>sid</c> (un portador de usuario no entra),
/// trae un único <c>sys_suite</c> igual al de XMS, su <c>azp</c> está en <c>Authorization:ServiceClients</c> y su <c>scope</c> incluye el permiso.
/// Lo que no cumple es <c>403</c>; sin token o con token inválido, <c>401</c> del esquema.
/// </summary>
internal sealed class ServiceCallerHandler(IOptionsMonitor<ServiceClientsSettings> clients) : AuthorizationHandler<ServiceCallerRequirement>
{
    internal const string SessionClaim = "sid";
    internal const string SystemSuiteClaim = "sys_suite";
    internal const string AuthorizedPartyClaim = "azp";
    internal const string ScopeClaim = "scope";

    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ServiceCallerRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);
        if (Accepts(context.User, requirement, clients.CurrentValue))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }

    /// <summary>Si el principal es un cliente de servicio admitido con el permiso.</summary>
    internal static bool Accepts(ClaimsPrincipal user, ServiceCallerRequirement requirement, ServiceClientsSettings settings)
    {
        var systems = user.FindAll(SystemSuiteClaim).Select(c => c.Value).ToList();
        var parties = user.FindAll(AuthorizedPartyClaim).Select(c => c.Value).ToList();
        return !user.HasClaim(c => c.Type == SessionClaim)
            && systems.Count == 1 && string.Equals(systems[0], settings.SystemSuite, StringComparison.Ordinal)
            && parties.Count == 1 && settings.ServiceClients.Contains(parties[0], StringComparer.Ordinal)
            && Scopes(user).Contains(requirement.Permission);
    }

    /// <summary>El <c>azp</c> del llamador, o <c>null</c>.</summary>
    internal static string? CallerOf(ClaimsPrincipal user) => user.FindFirst(AuthorizedPartyClaim)?.Value;

    private static HashSet<string> Scopes(ClaimsPrincipal user) =>
        user.FindAll(ScopeClaim).SelectMany(c => Values(c.Value)).ToHashSet(StringComparer.Ordinal);

    // UMS manda el scope como texto separado por espacios (RFC 8693); se tolera un arreglo JSON sin conceder nada que no diga.
    private static IEnumerable<string> Values(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.StartsWith('['))
        {
            try
            {
                return JsonSerializer.Deserialize<string[]>(trimmed)?.Where(v => !string.IsNullOrWhiteSpace(v)) ?? [];
            }
            catch (JsonException)
            {
                return [];
            }
        }

        return trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }
}
