using System.Collections.Concurrent;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>
/// Une la sesión de cada adaptador (registrada en el contenedor con el código del adaptador como nombre) con el transporte y la
/// configuración que arma <see cref="LogawareConnection"/>. El contenedor construye la fábrica de credencial antes de que exista el
/// transporte; esta tabla se resuelve recién al iniciar sesión, así que el orden de armado no importa. Singleton.
/// </summary>
public sealed class LogawareLoginBindings
{
    private readonly ConcurrentDictionary<string, (LogawareTransport Transport, LogawareRuntime Runtime)> _bindings = new(StringComparer.Ordinal);

    /// <summary>Asocia el transporte y la configuración de un adaptador; un adaptador se arma una sola vez por contenedor.</summary>
    /// <exception cref="InvalidOperationException">El adaptador ya tiene una conexión asociada.</exception>
    public void Bind(string adapter, LogawareTransport transport, LogawareRuntime runtime)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adapter);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(runtime);
        if (!_bindings.TryAdd(adapter, (transport, runtime)))
        {
            throw new InvalidOperationException($"El adaptador {adapter} ya tiene una conexión de LOGAWARE armada.");
        }
    }

    /// <summary>Retira la asociación de un adaptador (al desechar su conexión).</summary>
    public void Unbind(string adapter) => _bindings.TryRemove(adapter, out _);

    internal (LogawareTransport Transport, LogawareRuntime Runtime) Resolve(string adapter) =>
        _bindings.TryGetValue(adapter, out var binding)
            ? binding
            : throw new InvalidOperationException($"No hay una conexión de LOGAWARE armada para el adaptador {adapter}.");
}
