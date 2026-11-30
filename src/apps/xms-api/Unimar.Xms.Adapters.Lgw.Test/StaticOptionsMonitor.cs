using Microsoft.Extensions.Options;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>Monitor de opciones fijo para armar los servicios de la shell Resilience sin contenedor: toda clave recibe los mismos valores.</summary>
internal sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    where T : class
{
    public T CurrentValue => value;

    public T Get(string? name) => value;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}
