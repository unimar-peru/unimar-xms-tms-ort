using System.Security.Claims;
using Unimar.Xms.Application.Orders;

namespace Unimar.Xms.Presentation.Security;

/// <summary>
/// Asiento de cada llamada de servicio a la anulación (unimar_arch#ADR-0308 D7.2): el cliente (<c>azp</c>), el <c>jti</c> del token, la
/// clave de idempotencia y el resultado. Nunca el token ni la cabecera <c>Authorization</c> (ADR-0193).
/// </summary>
public sealed partial class CancellationAudit(ILogger<CancellationAudit> logger)
{
    /// <summary>Deja la traza de la llamada.</summary>
    public void Called(ClaimsPrincipal caller, string idempotencyKey, CancellationResult result)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(result);
        var entry = new AuditEntry(ServiceCallerHandler.CallerOf(caller) ?? "-", caller.FindFirst("jti")?.Value ?? "-", idempotencyKey, result.GetType().Name);
        Log(logger, entry);
    }

    private sealed record AuditEntry(string Caller, string TokenId, string IdempotencyKey, string Outcome);

    private static void Log(ILogger logger, AuditEntry entry) => Called(logger, entry.Caller, entry.TokenId, entry.IdempotencyKey, entry.Outcome);

#pragma warning disable S107 // Una propiedad estructurada por argumento: la plantilla impone la firma.
    [LoggerMessage(Level = LogLevel.Information, Message = "Anulación de servicio: azp={Caller} jti={TokenId} clave={IdempotencyKey} resultado={Outcome}.")]
    private static partial void Called(ILogger logger, string caller, string tokenId, string idempotencyKey, string outcome);
#pragma warning restore S107
}
