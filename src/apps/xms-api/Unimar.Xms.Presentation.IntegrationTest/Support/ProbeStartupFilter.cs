using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Unimar.Xms.Presentation.IntegrationTest.Support;

/// <summary>Añade, tras el pipeline de la API, una ruta que escribe un log con PII y credenciales.</summary>
internal sealed class ProbeStartupFilter : IStartupFilter
{
    public const string Email = "ana.perez@example.com";
    public const string Token = "tok-secreto-123";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return app =>
        {
            next(app);
            app.Use(async (context, pipeline) =>
            {
                if (context.Request.Path != XmsApiFactory.ProbePath)
                {
                    await pipeline();
                    return;
                }

                var logger = context.RequestServices.GetRequiredService<ILogger<ProbeStartupFilter>>();
                logger.LogInformation("Contacto {Email} con {Token} y {Nota}", Email, Token, $"escribir a {Email}");
                await context.Response.WriteAsync("ok");
            });
        };
    }
}
