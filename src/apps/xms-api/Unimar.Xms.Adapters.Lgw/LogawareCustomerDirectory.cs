using System.Collections.Concurrent;
using System.Text.Json;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Adapters;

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
    private readonly LogawareExistenceCheck _check = new(
        client, runtime, new ExistenceLookup(LogawareCalls.Customer, runtime.Options.Endpoints.Customer, runtime.Options.CustomerCacheTtl, "el cliente"));

    /// <inheritdoc />
    public Task<bool> ExistsAsync(string ruc, ProviderSession session, CancellationToken cancellationToken) =>
        _check.ExistsAsync(ruc, session, cancellationToken);
}

/// <summary>Una consulta de existencia de un maestro de LOGAWARE: su llamada, su ruta, la vigencia de la caché y qué se comprueba.</summary>
/// <param name="Code">Código de la llamada (<c>LGW-CLI-01</c>, <c>LGW-PRO-01</c>).</param>
/// <param name="Path">Ruta relativa a la URL base.</param>
/// <param name="CacheTtl">Vigencia de un documento ya comprobado.</param>
/// <param name="Subject">Qué se comprueba, para el mensaje de indisponibilidad («el cliente», «el transportista»).</param>
internal sealed record ExistenceLookup(AdapterCode Code, string Path, TimeSpan CacheTtl, string Subject);

/// <summary>
/// El patrón común de las consultas de existencia de maestros de LOGAWARE (CLI-01, PRO-01): caché solo de lo que existe (un alta
/// posterior debe verse enseguida); existe si responde con éxito; no existe si responde 404 o un rechazo de negocio; cualquier
/// otra respuesta es indisponibilidad (<see cref="LogawareUnavailableException"/>), nunca «no existe». El cuerpo es
/// <c>{ "numeroIdentificacion": … }</c>, <b>propuesta</b> hasta tener el Swagger (B-02). Ningún mensaje lleva el documento (S-34).
/// </summary>
internal sealed class LogawareExistenceCheck(LogawareApiClient client, LogawareRuntime runtime, ExistenceLookup lookup)
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _known = new(StringComparer.Ordinal);

    public async Task<bool> ExistsAsync(string document, ProviderSession session, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(document);
        if (_known.TryGetValue(document, out var until) && runtime.Time.GetUtcNow() < until)
        {
            return true;
        }

        var call = new LogawareCall(lookup.Code, runtime.Adapter, lookup.Path);
        var command = new LogawareCommand(call, JsonSerializer.Serialize(new { numeroIdentificacion = document }));
        var reply = await client.PostAsync(command, session, cancellationToken).ConfigureAwait(false);
        switch (reply.Kind)
        {
            case ReplyKind.Success:
                _known[document] = runtime.Time.GetUtcNow() + lookup.CacheTtl;
                return true;
            case ReplyKind.Business:
                return false;
            default:
                return reply.Status == 404
                    ? false
                    : throw new LogawareUnavailableException($"{lookup.Code}: LOGAWARE no pudo comprobar {lookup.Subject} (HTTP {reply.Status}).");
        }
    }
}
