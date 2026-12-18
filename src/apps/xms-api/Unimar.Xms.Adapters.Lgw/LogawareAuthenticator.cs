using System.Buffers.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Unimar.Shells.Net.Sessions;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>
/// Inicio de sesión en LOGAWARE por LO-01 (<c>LGW-LO-01</c>), con el contrato real (prueba en vivo del 2026-12-18):
/// <c>PUT</c> a <see cref="LogawareOptions.LoginUrl"/> (otro host que la API) con <c>{"UserName", "Password", "CompanyCode"}</c>,
/// resueltos de sus referencias en el momento de usarlos; responde
/// <c>{"Errors": [], "Token": "&lt;JWT&gt;", "UserName", "URLService", "Successful": true}</c>. El token es un JWT que dura 30
/// minutos y no se renueva solo: su vencimiento se toma del <c>exp</c> (sin validar la firma, que es de LOGAWARE). La fábrica recibe
/// su nombre (el código del adaptador) con <c>[ServiceKey]</c> y resuelve su transporte en <see cref="LogawareLoginBindings"/>.
/// Un rechazo del inicio de sesión es un fallo de configuración: se trata como indisponibilidad (infraestructura), no como fallo de
/// cada orden. Tras un rechazo de credenciales no se vuelve a intentar durante <see cref="LogawareSessionOptions.RejectedLoginCooldown"/>:
/// la cuenta de LOGAWARE se bloquea por intentos fallidos y la shell <c>Sessions</c> pide un inicio de sesión en cada llamada.
/// </summary>
public sealed class LogawareAuthenticator([ServiceKey] string adapter, LogawareLoginBindings bindings) : ISessionCredentialFactory
{
    private readonly Lock _gate = new();
    private DateTimeOffset? _blockedUntil;

    /// <inheritdoc />
    public async Task<SessionCredential> IssueAsync(CancellationToken cancellationToken)
    {
        var (transport, runtime) = bindings.Resolve(adapter);
        if (BlockedUntil(runtime.Time.GetUtcNow()) is { } until)
        {
            throw Cooling(until);
        }

        var credentials = runtime.Options.Credentials;
        var body = JsonSerializer.Serialize(new LoginBody(
            runtime.Secrets.Resolve(credentials.UsernameRef),
            runtime.Secrets.Resolve(credentials.PasswordRef),
            runtime.Secrets.Resolve(credentials.CompanyCodeRef)));
        var call = new LogawareCall(LogawareCalls.Login, runtime.Adapter, HttpMethod.Put, runtime.Routes.Login);
        var reply = await transport.SendAsync(call, new LogawareRequest(body), cancellationToken).ConfigureAwait(false);
        if (reply.Status is 400 or 401 or 403)
        {
            throw Reject(runtime, $"HTTP {reply.Status}", ErrorCount(reply.Body));
        }

        if (!reply.IsSuccess)
        {
            throw new LogawareUnavailableException($"{LogawareCalls.Login}: LOGAWARE no atendió el inicio de sesión (HTTP {reply.Status}).");
        }

        return Read(reply.Body, runtime);
    }

    /// <summary>El cuerpo de LO-01, con los nombres del contrato real (PascalCase, sin política de nombres).</summary>
    private sealed record LoginBody(string UserName, string Password, string CompanyCode);

    private DateTimeOffset? BlockedUntil(DateTimeOffset now)
    {
        lock (_gate)
        {
            return _blockedUntil is { } until && now < until ? until : null;
        }
    }

    private static LogawareUnavailableException Cooling(DateTimeOffset until) =>
        new($"{LogawareCalls.Login}: LOGAWARE rechazó las credenciales; no se reintenta el inicio de sesión hasta {until.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}.");

    // Activa el enfriamiento y lo registra una sola vez como Error: el número de errores que informó LOGAWARE, nunca el usuario,
    // la compañía ni el texto (puede repetir el usuario).
    private LogawareUnavailableException Reject(LogawareRuntime runtime, string cause, int errors)
    {
        var until = runtime.Time.GetUtcNow() + runtime.Options.Session.RejectedLoginCooldown;
        lock (_gate)
        {
            _blockedUntil = until;
        }

        runtime.Logger.LogError(
            "LOGAWARE rechazó las credenciales de {Adapter} en LO-01 ({Cause}, {Errors} errores): no se intenta otro inicio de sesión hasta {Until} para no bloquear la cuenta. Revise usuario, clave y código de compañía.",
            runtime.Adapter,
            cause,
            errors,
            until);
        return Cooling(until);
    }

    private SessionCredential Read(string body, LogawareRuntime runtime)
    {
        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(body);
            root = document.RootElement.Clone();
        }
        catch (JsonException error)
        {
            throw new LogawareUnavailableException($"{LogawareCalls.Login}: la respuesta no es JSON.", error);
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new LogawareUnavailableException($"{LogawareCalls.Login}: la respuesta no tiene la forma de LO-01.");
        }

        if (!root.TryGetProperty("Successful", out var successful) || successful.ValueKind != JsonValueKind.True)
        {
            throw Reject(runtime, "Successful distinto de true", ErrorCount(root));
        }

        var token = root.TryGetProperty("Token", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new LogawareUnavailableException($"{LogawareCalls.Login}: la respuesta no trae token.");
        }

        WarnIfServiceUrlDiffers(root, runtime);
        return new SessionCredential(token, ExpiresAt(token, runtime.Time.GetUtcNow()));
    }

    private static int ErrorCount(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object ? ErrorCount(document.RootElement) : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    private static int ErrorCount(JsonElement root) =>
        root.TryGetProperty("Errors", out var errors) && errors.ValueKind == JsonValueKind.Array ? errors.GetArrayLength() : 0;

    // LO-01 informa la URL de la API en URLService. XMS no enruta por ella (la URL base es configuración validada, D-038): si
    // difiere, solo avisa, para que quien opera corrija BaseUrl.
    private static void WarnIfServiceUrlDiffers(JsonElement root, LogawareRuntime runtime)
    {
        if (!root.TryGetProperty("URLService", out var service) || service.ValueKind != JsonValueKind.String
            || !Uri.TryCreate(service.GetString(), UriKind.Absolute, out var informed)
            || !Uri.TryCreate(runtime.Options.BaseUrl, UriKind.Absolute, out var configured))
        {
            return;
        }

        if (!string.Equals(Normalized(informed), Normalized(configured), StringComparison.OrdinalIgnoreCase))
        {
            runtime.Logger.LogWarning(
                "LO-01 de {Adapter} informa la URL de servicio {Informed}, distinta de la BaseUrl configurada {Configured}: XMS sigue usando la BaseUrl.",
                runtime.Adapter,
                Normalized(informed),
                Normalized(configured));
        }
    }

    private static string Normalized(Uri uri) => uri.GetLeftPart(UriPartial.Path).TrimEnd('/');

    /// <summary>
    /// El <c>exp</c> del JWT (segundos Unix), leído del segundo segmento en base64url sin validar la firma. <c>null</c> si no se puede
    /// leer o ya pasó: entonces la shell renueva a los <see cref="LogawareSessionOptions.RenewAfter"/>.
    /// </summary>
    internal static DateTimeOffset? ExpiresAt(string token, DateTimeOffset now)
    {
        var parts = token.Split('.');
        if (parts.Length != 3 || parts[1].Length == 0)
        {
            return null;
        }

        try
        {
            using var payload = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
            return ExpOf(payload.RootElement) is { } seconds && DateTimeOffset.FromUnixTimeSeconds(seconds) is var expiresAt && expiresAt > now
                ? expiresAt
                : null;
        }
        catch (Exception error) when (error is FormatException or JsonException)
        {
            // Sin vencimiento legible: renovación por RenewAfter.
            return null;
        }
    }

    private static long? ExpOf(JsonElement payload) =>
        payload.ValueKind == JsonValueKind.Object
        && payload.TryGetProperty("exp", out var exp)
        && exp.ValueKind == JsonValueKind.Number
        && exp.TryGetInt64(out var seconds)
        && seconds is > 0 and < MaxUnixSeconds
            ? seconds
            : null;

    // 9999-12-31T23:59:59Z + 1 s: lo que FromUnixTimeSeconds admite.
    private const long MaxUnixSeconds = 253402300800;
}
