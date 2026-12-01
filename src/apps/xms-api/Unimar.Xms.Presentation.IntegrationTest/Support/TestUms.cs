using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols;
using Unimar.Shells.Net.Security.Jwks.Testing;

namespace Unimar.Xms.Presentation.IntegrationTest.Support;

/// <summary>
/// Un UMS de prueba para las pruebas automatizadas (unimar_arch#ADR-0308 D5.7): firma con su propia clave y sirve su JWKS en memoria, así
/// que el host valida el portador de verdad (firma, emisor, audiencia y vigencia) sin desactivar nada.
/// </summary>
public static class TestUms
{
    public const string Issuer = "ums-api";
    public const string Audience = "xms-api";
    public const string KeyId = "kid-pruebas-xms";

    private static readonly RSA Key = RSA.Create(2048);

    /// <summary>El JWKS de prueba, el que el host descarga en lugar del de UMS.</summary>
    public static ScriptedJwksRetriever Jwks() => new(ScriptedJwksRetriever.Jwks((Key, KeyId)));

    /// <summary>Sustituye la lectura del JWKS del host por la de prueba.</summary>
    public static IWebHostBuilder WithTestUms(this IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDocumentRetriever>();
            services.AddSingleton<IDocumentRetriever>(Jwks());
        });

    /// <summary>Un token de cliente como el que emite UMS a <c>sil-api</c> (ADR-0308 D4), con los cambios que pida la prueba.</summary>
    public static string ServiceToken(Action<Dictionary<string, object>>? change = null)
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = "sil-api",
            ["azp"] = "sil-api",
            ["sys_suite"] = "XMS",
            ["scope"] = "tms_order.cancel",
            ["jti"] = Guid.NewGuid().ToString("N"),
        };
        change?.Invoke(claims);
        return HostileTokens.Signed(Key, KeyId, new BearerClaims(Issuer, Audience, claims));
    }

    /// <summary>La cabecera <c>Authorization</c> con el token de cliente.</summary>
    public static AuthenticationHeaderValue Bearer(string? token = null) => new("Bearer", token ?? ServiceToken());
}
