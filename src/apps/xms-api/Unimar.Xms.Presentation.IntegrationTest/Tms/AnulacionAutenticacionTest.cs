using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Unimar.Xms.Presentation.Endpoints.Tms;
using Unimar.Xms.Presentation.IntegrationTest.Support;

namespace Unimar.Xms.Presentation.IntegrationTest.Tms;

/// <summary>
/// unimar_arch#ADR-0308 D5: la anulación solo admite el token de cliente de UMS de un llamador de la lista con <c>tms_order.cancel</c>.
/// Lo demás es 401 (sin token o inválido) o 403 (no es el llamador o le falta el permiso), sin llegar a validar el cuerpo ni al TMS.
/// </summary>
public sealed class AnulacionAutenticacionTest(XmsApiFactory factory) : IClassFixture<XmsApiFactory>
{
    private const string Dispatch = "0193b5a0-1c2d-7e3f-8a4b-5c6d7e8f9a01";

    // Cuerpo inválido a propósito (acción «U»): si la autenticación pasa, la respuesta es 400 y no toca ni la base ni el TMS.
    private async Task<HttpResponseMessage> SendAsync(System.Net.Http.Headers.AuthenticationHeaderValue? authorization)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, OrderCancellationEndpoints.Path.TrimStart('/'))
        {
            Content = JsonContent.Create(new { dispatchId = Dispatch, serviceOrderCode = "OS-1", action = "U" }),
        };
        request.Headers.Add(OrderCancellationEndpoints.IdempotencyKeyHeader, Dispatch);
        request.Headers.Authorization = authorization;
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Sin_token_o_con_uno_que_no_firma_UMS_es_401_con_WWW_Authenticate()
    {
        using var none = await SendAsync(null);
        using var forged = await SendAsync(TestUms.Bearer(TestUms.ServiceToken() + "x"));

        none.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        none.Headers.WwwAuthenticate.Should().Contain(h => h.Scheme == "Bearer");
        forged.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    public static TheoryData<string> Rejected => new() { "token de usuario (sid)", "otro cliente", "sin permiso", "otro sistema" };

    [Theory]
    [MemberData(nameof(Rejected))]
    public async Task Un_token_valido_que_no_es_del_llamador_de_servicio_o_no_trae_el_permiso_es_403(string caso)
    {
        var token = TestUms.ServiceToken(claims =>
        {
            switch (caso)
            {
                case "token de usuario (sid)": claims["sid"] = "sesion-1"; break;
                case "otro cliente": claims["azp"] = "otro-api"; break;
                case "sin permiso": claims["scope"] = "tms_order.read"; break;
                default: claims["sys_suite"] = "SIL"; break;
            }
        });

        using var response = await SendAsync(TestUms.Bearer(token));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden, caso);
    }

    [Fact]
    public async Task El_token_de_cliente_de_sil_api_con_el_permiso_pasa_a_la_validacion_del_cuerpo()
    {
        using var response = await SendAsync(TestUms.Bearer());

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, "autenticado y autorizado; el cuerpo trae action «U»");
    }
}
