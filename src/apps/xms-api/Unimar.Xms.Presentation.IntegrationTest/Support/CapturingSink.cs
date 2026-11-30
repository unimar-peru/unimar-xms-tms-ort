using System.Collections.Concurrent;
using Serilog.Core;
using Serilog.Events;

namespace Unimar.Xms.Presentation.IntegrationTest.Support;

/// <summary>Sink de Serilog que guarda los eventos en memoria; se inyecta por DI (ReadFrom.Services).</summary>
public sealed class CapturingSink : ILogEventSink
{
    private readonly ConcurrentQueue<LogEvent> _events = new();

    public IReadOnlyList<LogEvent> Events => [.. _events];

    public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);

    public void Clear() => _events.Clear();
}
