using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Unimar.Shells.Net.Leadership;
using Unimar.Shells.Net.Resilience;
using Unimar.Shells.Net.Sessions;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Infrastructure.Messaging;

namespace Unimar.Xms.Presentation.Observability;

/// <summary>
/// Trazas y métricas con OpenTelemetry (ADR-0094, ADR-0096): ASP.NET Core, HttpClient y runtime. Se exporta por OTLP
/// solo si hay colector (<c>Observability:Tracing:OtlpEndpoint</c> u <c>OpenTelemetry:Endpoint</c>); sin él, se recoge
/// en proceso y no se exporta. <c>Observability:Enabled=false</c> lo apaga por completo. Se descartan
/// <c>url.query</c> y <c>http.target</c>, donde pueden viajar datos personales (ADR-0065).
/// </summary>
public static class XmsOpenTelemetryExtensions
{
    /// <summary>Nombre del servicio en los recursos de OpenTelemetry: contrato de telemetría de dev-infra.</summary>
    public const string ServiceName = "xms-acl";

    /// <summary>Sistema de la suite (<c>service.namespace</c>).</summary>
    public const string ServiceNamespace = "xms";

    internal static readonly string[] QueryBearingTags = ["url.query", "http.target", "url.full", "http.url"];

    /// <summary>Si la observabilidad está activa (por omisión, sí).</summary>
    public static bool IsEnabled(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetValue("Observability:Enabled", true);
    }

    /// <summary>Endpoint OTLP configurado, o <c>null</c> si no hay colector.</summary>
    internal static string? OtlpEndpoint(IConfiguration configuration) =>
        configuration["Observability:Tracing:OtlpEndpoint"] ?? configuration["OpenTelemetry:Endpoint"];

    /// <summary>Entorno en minúscula, como la etiqueta de los logs, para correlacionar las tres señales (ADR-0096 §2.1).</summary>
    internal static string Environment(IConfiguration configuration, IHostEnvironment environment) =>
        (configuration["Observability:Environment"] ?? environment.EnvironmentName).ToLowerInvariant();

    public static IServiceCollection AddXmsObservability(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        if (!IsEnabled(configuration))
        {
            return services;
        }

        var resource = BuildResource(configuration, environment);
        var endpoint = OtlpEndpoint(configuration);

        var otel = services.AddOpenTelemetry();
        otel.WithTracing(tracing => ConfigureTracing(tracing, resource, endpoint));
        otel.WithMetrics(metrics => ConfigureMetrics(metrics, resource, endpoint));
        return services;
    }

    private static void ConfigureTracing(TracerProviderBuilder tracing, ResourceBuilder resource, string? endpoint)
    {
        tracing
            .SetResourceBuilder(resource)
            // Las trazas de XMS (orden y pasos de la tubería) y las del bloque de mensajería (consumo y relay).
            // y el span por método de los aspectos de la shell Aop (un span por paso de la tubería, D-043).
            .AddSource(XmsTelemetry.SourceName, XmsMessaging.MeterName, Unimar.Shells.Net.Aop.AopInstrumentation.ActivitySourceName)
            .AddAspNetCoreInstrumentation(options =>
            {
                options.RecordException = true;
                options.Filter = http => !http.Request.Path.StartsWithSegments("/health");
                options.EnrichWithHttpRequest = (activity, _) => StripQuery(activity);
                options.EnrichWithHttpResponse = (activity, _) => StripQuery(activity);
            })
            .AddHttpClientInstrumentation(options =>
            {
                options.RecordException = true;
                options.EnrichWithHttpRequestMessage = (activity, _) => StripQuery(activity);
                options.EnrichWithHttpResponseMessage = (activity, _) => StripQuery(activity);
            });
        if (!string.IsNullOrWhiteSpace(endpoint))
        {
            tracing.AddOtlpExporter(otlp => otlp.Endpoint = new Uri(endpoint));
        }
    }

    private static void ConfigureMetrics(MeterProviderBuilder metrics, ResourceBuilder resource, string? endpoint)
    {
        metrics
            .SetResourceBuilder(resource)
            // Las métricas de XMS (xms.orders.*), las del bloque de mensajería (xms.kafka.*, xms.outbox.*) y las de etapa de la shell Aop (unimar.aop.duration/failures, D-044) y las de resiliencia de la shell Resilience (unimar.resilience.*, D-045) y las de la elección de líder de la shell Leadership (leadership.*, D-046) y las de sesión de la shell Sessions (unimar.sessions.*, D-047).
            .AddMeter(XmsTelemetry.SourceName, XmsMessaging.MeterName, Unimar.Shells.Net.Aop.AopMetrics.MeterName, ResilienceMetrics.MeterName, LeadershipMetrics.MeterName, SessionMetrics.MeterName)
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddRuntimeInstrumentation();
        if (!string.IsNullOrWhiteSpace(endpoint))
        {
            metrics.AddOtlpExporter(otlp => otlp.Endpoint = new Uri(endpoint));
        }
    }

    private static ResourceBuilder BuildResource(IConfiguration configuration, IHostEnvironment environment) =>
        ResourceBuilder.CreateDefault()
            .AddService(
                ServiceName,
                serviceNamespace: ServiceNamespace,
                serviceVersion: configuration["Observability:Tracing:ServiceVersion"] ?? "1.0.0",
                autoGenerateServiceInstanceId: true)
            .AddAttributes([new KeyValuePair<string, object>("deployment.environment.name", Environment(configuration, environment))])
            .AddTelemetrySdk()
            .AddEnvironmentVariableDetector();

    private static void StripQuery(System.Diagnostics.Activity activity)
    {
        foreach (var tag in QueryBearingTags)
        {
            activity.SetTag(tag, null);
        }
    }
}
