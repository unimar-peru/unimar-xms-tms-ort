using Serilog;
using Unimar.Xms.Presentation.Bootstrapping;
using Unimar.Xms.Presentation.Configuration;
using Unimar.Xms.Presentation.Endpoints.Health;
using Unimar.Xms.Presentation.Endpoints.Tms;
using Unimar.Xms.Presentation.Observability;
using Unimar.Xms.Presentation.Security;

// ADR-0193 / S-34: logger de arranque con el saneador de PII, desde la primera línea. UseSerilog (abajo) conserva este
// logger estático (preserveStaticLogger), así que lo que falle antes de que exista la configuración también sale saneado.
Log.Logger = StartupLogging.Configure().WriteTo.Console().CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    // D-012: un archivo por adaptador (JSON por defecto, YAML opcional); el entorno y la línea de comandos siguen mandando.
    builder.Configuration.AddXmsAdapterFiles(Path.Combine(builder.Environment.ContentRootPath, "config", "adapters"));
    builder.Configuration.AddEnvironmentVariables();
    builder.Configuration.AddCommandLine(args);

    // ADR-0065: Serilog reemplaza a los proveedores de logging por defecto; preserveStaticLogger evita que cada host de
    // pruebas pise Log.Logger. ReadFrom.Services deja que las pruebas añadan sinks por inyección de dependencias.
    builder.Host.UseSerilog(
        (context, services, logger) => logger
            .ConfigureXmsSerilog(context.Configuration, context.HostingEnvironment)
            .ReadFrom.Services(services),
        preserveStaticLogger: true);

    // ADR-0171: la composición va en bloques ordenados; Program solo los encadena.
    builder.Services.AddXmsApiServiceBootstrappers(builder.Configuration, builder.Environment);
    // unimar_arch#ADR-0308 D5: las rutas de servicio exigen el token de cliente de UMS; sin interruptor para apagarlo.
    builder.Services.AddXmsServiceAuthentication(builder.Environment);

    var app = builder.Build();

    // ADR-0258: HSTS y redirección a HTTPS fuera de Development; el filtro de hosts ya corrió antes de toda la cadena.
    app.UseXmsTransportSecurity();

    // El transactionId se acuña (ADR-0284: no se adopta nada de fuera) ANTES de la línea de log de la petición, para que esa línea también lo lleve.
    app.UseMiddleware<TransactionIdMiddleware>();
    // Una línea por petición con método, ruta (sin cadena de consulta), estado y duración.
    app.UseSerilogRequestLogging(options =>
    {
        // Sin esto escribe en el Log.Logger estático, que con preserveStaticLogger nadie configura, y la línea se pierde.
        options.Logger = app.Services.GetRequiredService<Serilog.ILogger>();
        // Las sondas de salud correctas, en Debug (como el gateway): no tapan el tráfico. Si fallan, conservan su nivel.
        options.GetLevel = RequestLogLevels.QuietHealthProbes(options.GetLevel);
    });
    app.UseExceptionHandler();
    app.UseStatusCodePages();
    app.UseAuthentication();
    app.UseAuthorization();

    app.MapHealthEndpoints();
    // D-058: la anulación síncrona que pide SIL (ADR-0304 D8), solo con el token de cliente de UMS (ADR-0308, D-060).
    app.MapOrderCancellationEndpoints();

    await app.RunAsync();
}
catch (Exception exception) when (exception is not HostAbortedException)
{
    // Un fallo de arranque (validación de opciones, configuración, dependencia) sale por el logger saneado y se relanza con
    // el mensaje ya enmascarado: la excepción original, con su cadena de conexión, no llega a la salida de error del proceso.
    throw StartupLogging.ReportFailure(Log.Logger, exception);
}
finally
{
    await Log.CloseAndFlushAsync();
}

namespace Unimar.Xms.Presentation
{
    /// <summary>Punto de entrada, expuesto para WebApplicationFactory en las pruebas de integración.</summary>
    public partial class Program;
}
