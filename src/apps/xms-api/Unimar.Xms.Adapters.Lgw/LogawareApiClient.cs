using Unimar.Shells.Net.Sessions;
using Unimar.Xms.Application.Pipeline;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>
/// Llamadas autenticadas a LOGAWARE con la recuperación reactiva de la sesión (RF-XMS-007, CA-XMS-013): el token viaja siempre en
/// <c>Authorization: Bearer</c> (contrato real: el Swagger declara el esquema <c>Bearer</c> y no hay token en el cuerpo). Ante un error
/// de autenticación la shell <c>Sessions</c> invalida el token y se autentica de nuevo <b>una sola vez</b> (<c>ExecuteAsync</c> con el
/// token ya tomado), repitiendo la llamada con el mismo cuerpo (el <c>erpCodigo</c> es la clave, así que repetir no duplica). Si el
/// error persiste es una falla técnica (<see cref="LogawareUnavailableException"/>).
/// </summary>
public sealed class LogawareApiClient(LogawareTransport transport, ISessionTokenProvider sessions, LogawareRuntime runtime)
{
    private readonly LogawareReplyReader _reader = new(runtime.Catalog);

    /// <summary>Envía la llamada (con su método y su URL) con el token de la sesión; devuelve la respuesta ya interpretada.</summary>
    public async Task<LogawareReply> SendAsync(LogawareCommand command, ProviderSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(session);
        var token = session.Token ?? await sessions.GetTokenAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // La shell hace el único reintento: invalida el token rechazado, toma otro y repite la llamada; el primer intento usa el
            // token que el pipeline ya tomó en el ProviderSession (sin un segundo GetTokenAsync).
            return await sessions.ExecuteAsync(token, (current, ct) => SendAuthenticatedAsync(command, current, ct), cancellationToken).ConfigureAwait(false);
        }
        catch (CredentialRejectedException)
        {
            throw new LogawareUnavailableException($"{command.Call.Code}: LOGAWARE sigue rechazando la sesión tras volver a autenticarse.");
        }
    }

    /// <summary>Un intento: traduce el rechazo de autenticación de LOGAWARE a la señal que la shell reintenta.</summary>
    private async Task<LogawareReply> SendAuthenticatedAsync(LogawareCommand command, string token, CancellationToken cancellationToken)
    {
        var raw = await transport.SendAsync(command.Call, new LogawareRequest(command.Json, token), cancellationToken).ConfigureAwait(false);
        var reply = _reader.Read(raw);
        return reply.Kind == ReplyKind.Authentication
            ? throw new CredentialRejectedException($"{command.Call.Code}: LOGAWARE rechazó el token de la sesión.")
            : reply;
    }
}
