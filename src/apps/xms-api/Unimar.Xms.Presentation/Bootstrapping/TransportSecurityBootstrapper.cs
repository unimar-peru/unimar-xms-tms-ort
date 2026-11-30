using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.Extensions.Options;
using Unimar.Shells.Net.Bootstrapper.Interface;
using Unimar.Xms.Presentation.Configuration;

namespace Unimar.Xms.Presentation.Bootstrapping;

/// <summary>
/// Borde HTTP fuera de la estación de trabajo (ADR-0258): hosts declarados (D3), redirección permanente 308 a HTTPS
/// (D1) y HSTS con rampa (D5). Las dos validaciones corren al ARRANCAR el anfitrión (<c>ValidateOnStart</c>), sobre la
/// configuración ya completa. XMS no tiene Ingress ni IIS propios en este repositorio: el TLS lo termina el borde del
/// entorno (D2) y esta pieza solo impide servir con una configuración que lo deje sin efecto.
/// </summary>
public sealed class TransportSecurityBootstrapper(IServiceCollection services) : IBootstrapper<IServiceCollection>
{
    /// <inheritdoc />
    public IServiceCollection? Result { get; private set; } = services;

    /// <inheritdoc />
    public void Run()
    {
        ArgumentNullException.ThrowIfNull(Result);

        Result.AddSingleton<IValidateOptions<HostFilteringOptions>, AllowedHostsValidator>();
        Result.AddOptions<HostFilteringOptions>().ValidateOnStart();

        Result.AddOptions<HstsSettings>()
            .BindConfiguration(HstsSettings.SectionName)
            .Validate(settings => settings.IsValid, HstsSettings.InvalidMessage)
            .ValidateOnStart();
        Result.AddOptions<HstsOptions>()
            .Configure<IOptions<HstsSettings>>((hsts, settings) =>
            {
                hsts.MaxAge = TimeSpan.FromSeconds(settings.Value.MaxAgeSeconds);
                hsts.IncludeSubDomains = true;
                hsts.Preload = false;
            });

        // D1: permanente y conservando el método (308); el valor por omisión de ASP.NET Core es 307.
        Result.AddHttpsRedirection(options => options.RedirectStatusCode = StatusCodes.Status308PermanentRedirect);
    }
}

/// <summary>Pipeline del borde HTTP (ADR-0258 D1 y D5): solo fuera de la estación de trabajo.</summary>
public static class TransportSecurityPipeline
{
    /// <summary>
    /// Añade HSTS y la redirección a HTTPS salvo en Development. El filtro de hosts de ASP.NET Core corre antes que toda
    /// la cadena, así que la redirección nunca se construye con un <c>Host</c> no declarado. La redirección solo actúa si
    /// el proceso conoce su puerto HTTPS (<c>HTTPS_PORT</c>, <c>ANCM_HTTPS_PORT</c> o un enlace HTTPS propio).
    /// </summary>
    public static WebApplication UseXmsTransportSecurity(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
            app.UseHttpsRedirection();
        }

        return app;
    }
}
