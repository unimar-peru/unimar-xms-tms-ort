using Unimar.Shells.Net.Sessions;
using Unimar.Xms.Application.Pipeline;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>Puerto «sesión» de LOGAWARE: entrega el token vigente del proveedor de la shell Sessions (un solo inicio de sesión a la vez).</summary>
public sealed class LogawareSession(ISessionTokenProvider sessions) : IProviderSession
{
    /// <inheritdoc />
    public async Task<ProviderSession> AcquireAsync(CancellationToken cancellationToken) =>
        new(await sessions.GetTokenAsync(cancellationToken).ConfigureAwait(false));
}
