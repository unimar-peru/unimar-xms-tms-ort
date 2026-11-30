using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;
using Serilog.Sinks.OpenTelemetry;

namespace Unimar.Xms.Presentation.Observability;

/// <summary>
/// Serilog como pipeline de logging de la API (ADR-0065): texto legible en Development y JSON compacto en el resto.
/// Con colector configurado, además se exportan por OTLP con <c>service.namespace=xms</c> (ADR-0094). Con
/// <c>Microsoft</c> en <c>Warning</c> no se registra el inicio de petición del framework, que lleva la cadena de consulta.
/// </summary>
public static class XmsSerilogConfiguration
{
    /// <summary>Configura el logger a partir de <c>Observability:Logging</c> y de la sección <c>Serilog</c>.</summary>
    public static LoggerConfiguration ConfigureXmsSerilog(
        this LoggerConfiguration loggerConfiguration,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(loggerConfiguration);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var section = configuration.GetSection("Observability:Logging");
        var format = section["ConsoleFormat"] ?? (environment.IsDevelopment() ? "Text" : "CompactJson");
        var minimum = section["MinimumLevel"] ?? (environment.IsDevelopment() ? "Debug" : "Information");

        loggerConfiguration
            .ReadFrom.Configuration(configuration)
            .Enrich.FromLogContext()
            .Enrich.WithMachineName()
            .Enrich.WithThreadId()
            .Enrich.With<ActivityTraceEnricher>()
            .Enrich.With<AdapterCodeEnricher>()
            .Enrich.With<StageEnricher>()
            // El saneador va el último: enmascara también lo que añadieron los demás enriquecedores.
            .Enrich.With<PiiSanitizerEnricher>()
            .MinimumLevel.Is(Enum.TryParse<LogEventLevel>(minimum, ignoreCase: true, out var level) ? level : LogEventLevel.Information)
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information);

        if (string.Equals(format, "CompactJson", StringComparison.OrdinalIgnoreCase))
        {
            loggerConfiguration.WriteTo.Console(new CompactJsonFormatter());
        }
        else
        {
            loggerConfiguration.WriteTo.Console(
                outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext} {Message:lj}{NewLine}{Exception}");
        }

        AddOtlpSink(loggerConfiguration, configuration, environment);

        return loggerConfiguration;
    }

    // ADR-0094: los logs viajan por OTLP al colector junto con trazas y métricas (mismo recurso, con trace_id y span_id).
    private static void AddOtlpSink(LoggerConfiguration loggerConfiguration, IConfiguration configuration, IHostEnvironment environment)
    {
        var endpoint = XmsOpenTelemetryExtensions.OtlpEndpoint(configuration);
        if (!XmsOpenTelemetryExtensions.IsEnabled(configuration) || string.IsNullOrWhiteSpace(endpoint))
        {
            return;
        }

        loggerConfiguration.WriteTo.OpenTelemetry(otlp =>
        {
            otlp.Endpoint = endpoint;
            otlp.Protocol = OtlpProtocol.Grpc;
            otlp.ResourceAttributes = new Dictionary<string, object>
            {
                ["service.name"] = XmsOpenTelemetryExtensions.ServiceName,
                ["service.namespace"] = XmsOpenTelemetryExtensions.ServiceNamespace,
                ["service.version"] = configuration["Observability:Tracing:ServiceVersion"] ?? "1.0.0",
                ["deployment.environment.name"] = XmsOpenTelemetryExtensions.Environment(configuration, environment),
            };
        });
    }
}
