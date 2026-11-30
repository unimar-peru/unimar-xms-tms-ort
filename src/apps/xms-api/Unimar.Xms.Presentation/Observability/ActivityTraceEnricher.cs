using System.Diagnostics;
using Serilog.Core;
using Serilog.Events;

namespace Unimar.Xms.Presentation.Observability;

/// <summary>
/// Añade <c>traceId</c> y <c>spanId</c> del contexto W3C (<see cref="Activity.Current"/>) a toda línea de log
/// (ADR-0046, ADR-0096 §2.1): correlaciona logs y trazas sin depender de un sink de OpenTelemetry.
/// </summary>
public sealed class ActivityTraceEnricher : ILogEventEnricher
{
    /// <inheritdoc />
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        ArgumentNullException.ThrowIfNull(propertyFactory);
        if (Activity.Current is not { IdFormat: ActivityIdFormat.W3C } activity)
        {
            return;
        }

        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("traceId", activity.TraceId.ToString()));
        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("spanId", activity.SpanId.ToString()));
    }
}
