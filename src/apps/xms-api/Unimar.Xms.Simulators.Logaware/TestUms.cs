using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Unimar.Xms.Simulators.Logaware;

/// <summary>
/// Un UMS de pruebas dentro del simulador, solo para el E2E local (unimar_arch#ADR-0308 D5.7: las pruebas firman con su propio JWKS):
/// <c>GET /ums/.well-known/jwks.json</c> publica la clave pública y <c>POST /ums/api/v1/auth/token</c> emite el token de cliente de D2 y D4
/// (<c>client_credentials</c>, 5 minutos, sin <c>sid</c>) al cliente del <c>Basic</c>. No comprueba el secreto: no es UMS ni se despliega.
/// </summary>
public static class TestUms
{
    /// <summary>Ruta del JWKS de pruebas.</summary>
    public const string JwksPath = "/ums/.well-known/jwks.json";

    /// <summary>Ruta del token de cliente de pruebas (la de ADR-0308 D2.1 bajo <c>/ums</c>).</summary>
    public const string TokenPath = "/ums/api/v1/auth/token";

    /// <summary>Emisor, como el de UMS en desarrollo.</summary>
    public const string Issuer = "ums-api";

    private const string KeyId = "simulador-ums";

    private static readonly RSA Key = RSA.Create(2048);

    /// <summary>Registra las dos rutas.</summary>
    public static void Map(WebApplication app, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(time);
        app.MapGet(JwksPath, () => Results.Json(Jwks()));
        app.MapPost(TokenPath, async (HttpRequest request) =>
        {
            var form = await request.ReadFormAsync().ConfigureAwait(false);
            var client = ClientOf(request.Headers.Authorization.ToString());
            if (client is null)
            {
                return Results.Json(new { error = "invalid_client" }, statusCode: StatusCodes.Status401Unauthorized);
            }

            if (form["grant_type"] != "client_credentials" || string.IsNullOrWhiteSpace(form["audience"]))
            {
                return Results.Json(new { error = "invalid_request" }, statusCode: StatusCodes.Status400BadRequest);
            }

            var scope = string.IsNullOrWhiteSpace(form["scope"]) ? "tms_order.cancel" : form["scope"].ToString();
            var token = Sign((client, form["audience"].ToString(), scope), time.GetUtcNow());
            return Results.Json(new { access_token = token, token_type = "Bearer", expires_in = 300, scope });
        });
    }

    private static object Jwks()
    {
        var p = Key.ExportParameters(false);
        return new { keys = new[] { new { kty = "RSA", use = "sig", alg = "RS256", kid = KeyId, n = Base64Url(p.Modulus!), e = Base64Url(p.Exponent!) } } };
    }

    private static string? ClientOf(string authorization)
    {
        if (!authorization.StartsWith("Basic ", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            var pair = Encoding.UTF8.GetString(Convert.FromBase64String(authorization[6..].Trim()));
            var client = pair.Split(':', 2)[0];
            return string.IsNullOrWhiteSpace(client) ? null : client;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string Sign((string Client, string Audience, string Scope) grant, DateTimeOffset now)
    {
        var (client, audience, scope) = grant;
        var header = new { alg = "RS256", typ = "JWT", kid = KeyId };
        var payload = new Dictionary<string, object>
        {
            ["iss"] = Issuer, ["sub"] = client, ["azp"] = client, ["aud"] = audience, ["sys_suite"] = "XMS", ["scope"] = scope,
            ["jti"] = Guid.NewGuid().ToString("N"), ["iat"] = now.ToUnixTimeSeconds(), ["nbf"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.AddMinutes(5).ToUnixTimeSeconds(),
        };
        var unsigned = $"{Base64Url(JsonSerializer.SerializeToUtf8Bytes(header))}.{Base64Url(JsonSerializer.SerializeToUtf8Bytes(payload))}";
        var signature = Key.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{unsigned}.{Base64Url(signature)}";
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
