using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Shells.Net.Sessions;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>
/// Inicio de sesión en LOGAWARE por LO-01 (<c>LGW-LO-01</c>): usuario y clave de sistema, resueltos de sus referencias en el
/// momento de usarlos, y un token que dura 20 minutos y no se renueva solo (F-001). Los nombres de los campos del cuerpo son
/// <b>propuesta</b> hasta tener el Swagger (B-02). La fábrica recibe su nombre (el código del adaptador) con <c>[ServiceKey]</c> y resuelve su transporte en <see cref="LogawareLoginBindings"/>. Un rechazo del inicio de sesión es un fallo de configuración: se trata como
/// indisponibilidad (infraestructura), no como fallo de cada orden.
/// </summary>
public sealed class LogawareAuthenticator([ServiceKey] string adapter, LogawareLoginBindings bindings) : ISessionCredentialFactory
{
    /// <inheritdoc />
    public async Task<SessionCredential> IssueAsync(CancellationToken cancellationToken)
    {
        var (transport, runtime) = bindings.Resolve(adapter);
        var credentials = runtime.Options.Credentials;
        var body = JsonSerializer.Serialize(new
        {
            usuario = runtime.Secrets.Resolve(credentials.UsernameRef),
            clave = runtime.Secrets.Resolve(credentials.PasswordRef),
        });
        var call = new LogawareCall(LogawareCalls.Login, runtime.Adapter, runtime.Options.Endpoints.Login);
        var reply = await transport.PostAsync(call, new LogawareRequest(body), cancellationToken).ConfigureAwait(false);
        if (!reply.IsSuccess)
        {
            throw new LogawareUnavailableException($"{LogawareCalls.Login}: LOGAWARE rechazó el inicio de sesión (HTTP {reply.Status}).");
        }

        return Read(reply.Body, runtime);
    }

    private static SessionCredential Read(string body, LogawareRuntime runtime)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var token = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("token", out var value) ? value.GetString() : null;
            return string.IsNullOrWhiteSpace(token)
                ? throw new LogawareUnavailableException($"{LogawareCalls.Login}: la respuesta no trae token.")
                : new SessionCredential(token, ExpiresAt(root, runtime));
        }
        catch (JsonException error)
        {
            throw new LogawareUnavailableException($"{LogawareCalls.Login}: la respuesta no es JSON.", error);
        }
    }

    private static DateTimeOffset? ExpiresAt(JsonElement root, LogawareRuntime runtime) =>
        root.TryGetProperty("expiraEn", out var seconds) && seconds.ValueKind == JsonValueKind.Number && seconds.TryGetInt32(out var value) && value > 0
            ? runtime.Time.GetUtcNow().AddSeconds(value)
            : null;
}
