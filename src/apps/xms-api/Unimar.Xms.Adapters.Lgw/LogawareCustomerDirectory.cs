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
/// CLI-01 (<c>LGW-CLI-01</c>): el RUC debe existir en LOGAWARE antes de enviar la orden (R-09). Contrato real (Swagger y prueba en
/// vivo del 2026-12-18): <c>GET /api/Client/Client-01</c> con el cuerpo <c>{"identificador": "&lt;RUC&gt;"}</c>, que responde
/// <c>{"errors": [], "data": [ … ], "isSuccess": true}</c>; un RUC que no está da <c>data</c> vacía. Con caché diaria de lo ya
/// comprobado (solo los que existen: un cliente dado de alta después debe poder verse enseguida).
/// </summary>
public sealed class LogawareCustomerDirectory(LogawareApiClient client, LogawareRuntime runtime) : ICustomerDirectory
{
    private readonly LogawareExistenceCheck _check = new(
        client,
        runtime,
        new ExistenceLookup(
            LogawareCalls.Customer,
            HttpMethod.Get,
            runtime.Options.Endpoints.Customer,
            document => JsonSerializer.Serialize(new { identificador = document }),
            runtime.Options.CustomerCacheTtl,
            "el cliente"));

    /// <inheritdoc />
    public Task<bool> ExistsAsync(string ruc, ProviderSession session, CancellationToken cancellationToken) =>
        _check.ExistsAsync(ruc, session, cancellationToken);
}

/// <summary>Una consulta de existencia de un maestro de LOGAWARE: su llamada, su método, su ruta, su cuerpo, la vigencia de la caché y qué se comprueba.</summary>
/// <param name="Code">Código de la llamada (<c>LGW-CLI-01</c>, <c>LGW-PRO-01</c>).</param>
/// <param name="Method">Método HTTP (las dos consultas reales son <c>GET</c>).</param>
/// <param name="Path">Ruta relativa a la URL base.</param>
/// <param name="Body">Cuerpo JSON para un documento; <c>null</c> si la consulta no lleva cuerpo.</param>
/// <param name="CacheTtl">Vigencia de un documento ya comprobado.</param>
/// <param name="Subject">Qué se comprueba, para el mensaje de indisponibilidad («el cliente», «el transportista»).</param>
internal sealed record ExistenceLookup(AdapterCode Code, HttpMethod Method, string Path, Func<string, string?> Body, TimeSpan CacheTtl, string Subject);

/// <summary>
/// El patrón común de las consultas de existencia de maestros de LOGAWARE (CLI-01, PRO-01): existe solo si la respuesta es un
/// éxito (<c>isSuccess</c> verdadero) y algún elemento de <c>data</c> tiene <c>identificador</c> igual al documento (sin distinguir
/// espacios alrededor); un éxito sin coincidencia es «no existe». Un rechazo de negocio (HTTP 400 o <c>isSuccess</c> falso) es que
/// la consulta está mal formada, no que el maestro falte: <see cref="LogawareProtocolException"/>. Cualquier otra respuesta,
/// incluido un 404 (ruta mal configurada), es indisponibilidad (<see cref="LogawareUnavailableException"/>), nunca «no existe».
/// Caché solo de lo que existe (un alta posterior debe verse enseguida). Ningún mensaje lleva el documento (S-34).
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

        var call = new LogawareCall(lookup.Code, runtime.Adapter, lookup.Method, runtime.Routes.Api(lookup.Path));
        var reply = await client.SendAsync(new LogawareCommand(call, lookup.Body(document)), session, cancellationToken).ConfigureAwait(false);
        switch (reply.Kind)
        {
            case ReplyKind.Success:
                var exists = Contains(reply, document.Trim());
                if (exists)
                {
                    _known[document] = runtime.Time.GetUtcNow() + lookup.CacheTtl;
                }

                return exists;
            case ReplyKind.Business:
                throw new LogawareProtocolException($"{lookup.Code}: LOGAWARE rechazó la consulta de {lookup.Subject} (HTTP {reply.Status}).");
            default:
                throw new LogawareUnavailableException($"{lookup.Code}: LOGAWARE no pudo comprobar {lookup.Subject} (HTTP {reply.Status}).");
        }
    }

    private static bool Contains(LogawareReply reply, string document) =>
        LogawareData.Items(reply.Body).Any(item =>
            item.ValueKind == JsonValueKind.Object
            && item.TryGetProperty("identificador", out var value)
            && value.ValueKind == JsonValueKind.String
            && string.Equals(value.GetString()?.Trim(), document, StringComparison.Ordinal));
}
