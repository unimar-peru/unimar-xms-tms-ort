using System.Collections.Concurrent;
using System.Text.Json;
using Unimar.Xms.Application.Pipeline;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>Puerto: comprobar que un cliente existe en LOGAWARE (CLI-01, <c>LGW-CLI-01</c>).</summary>
public interface ICustomerDirectory
{
    /// <summary>Si el RUC existe en LOGAWARE; lanza si LOGAWARE no está disponible.</summary>
    Task<bool> ExistsAsync(string ruc, ProviderSession session, CancellationToken cancellationToken);
}

/// <summary>
/// CLI-01 (<c>LGW-CLI-01</c>): el RUC debe existir en LOGAWARE antes de enviar la orden (R-09). Con caché diaria de lo ya
/// comprobado (solo los que existen: un cliente dado de alta después debe poder verse enseguida). El formato de la consulta es
/// <b>propuesta</b> hasta tener el Swagger (B-02): existe si responde con éxito; no existe si responde 404 o un rechazo.
/// </summary>
public sealed class LogawareCustomerDirectory(LogawareApiClient client, LogawareRuntime runtime) : ICustomerDirectory
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _known = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public async Task<bool> ExistsAsync(string ruc, ProviderSession session, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruc);
        if (_known.TryGetValue(ruc, out var until) && runtime.Time.GetUtcNow() < until)
        {
            return true;
        }

        var call = new LogawareCall(LogawareCalls.Customer, runtime.Adapter, runtime.Options.Endpoints.Customer);
        var command = new LogawareCommand(call, JsonSerializer.Serialize(new { numeroIdentificacion = ruc }));
        var reply = await client.PostAsync(command, session, cancellationToken).ConfigureAwait(false);
        switch (reply.Kind)
        {
            case ReplyKind.Success:
                _known[ruc] = runtime.Time.GetUtcNow() + runtime.Options.CustomerCacheTtl;
                return true;
            case ReplyKind.Business:
                return false;
            default:
                return reply.Status == 404
                    ? false
                    : throw new LogawareUnavailableException($"{LogawareCalls.Customer}: LOGAWARE no pudo comprobar el cliente (HTTP {reply.Status}).");
        }
    }
}
