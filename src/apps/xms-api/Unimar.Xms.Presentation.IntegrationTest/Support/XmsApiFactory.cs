using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;

namespace Unimar.Xms.Presentation.IntegrationTest.Support;

/// <summary>
/// Host real de XMS en proceso con un sink en memoria y una sonda de prueba (<c>/probe</c>) que registra un contacto con
/// PII, añadida DESPUÉS del pipeline de la API para que pase por el middleware de transacción y por el registro.
/// </summary>
public sealed class XmsApiFactory : WebApplicationFactory<Program>
{
    public const string ProbePath = "/probe";

    public CapturingSink Sink { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.WithTestUms();
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<ILogEventSink>(Sink);
            services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, ProbeStartupFilter>();
        });
    }
}
