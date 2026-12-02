using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Unimar.Xms.Presentation.Endpoints.Tms;
using Unimar.Xms.Presentation.IntegrationTest.Support;

namespace Unimar.Xms.Presentation.IntegrationTest.Tms;

/// <summary>D-058: la petición de anulación mal formada es 400 antes de tocar nada (sin base ni tercero).</summary>
public sealed class AnulacionValidacionTest(XmsApiFactory factory) : IClassFixture<XmsApiFactory>
{
    private static readonly Guid Dispatch = Guid.Parse("0193b5a0-1c2d-7e3f-8a4b-5c6d7e8f9a01");

    public static TheoryData<string, string?, string> Malformed => new()
    {
        { "sin clave", null, """{"dispatchId":"0193b5a0-1c2d-7e3f-8a4b-5c6d7e8f9a01","serviceOrderCode":"OS-1","action":"C"}""" },
        { "clave distinta del envío", Guid.NewGuid().ToString("D"), """{"dispatchId":"0193b5a0-1c2d-7e3f-8a4b-5c6d7e8f9a01","serviceOrderCode":"OS-1","action":"C"}""" },
        { "sin envío", Dispatch.ToString("D"), """{"serviceOrderCode":"OS-1","action":"C"}""" },
        { "sin número ERP", Dispatch.ToString("D"), """{"dispatchId":"0193b5a0-1c2d-7e3f-8a4b-5c6d7e8f9a01","action":"C"}""" },
        { "otra acción", Dispatch.ToString("D"), """{"dispatchId":"0193b5a0-1c2d-7e3f-8a4b-5c6d7e8f9a01","serviceOrderCode":"OS-1","action":"U"}""" },
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public async Task Una_peticion_mal_formada_es_400_como_problem_details(string caso, string? key, string body)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, OrderCancellationEndpoints.Path.TrimStart('/'))
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        if (key is not null)
        {
            request.Headers.Add(OrderCancellationEndpoints.IdempotencyKeyHeader, key);
        }

        request.Headers.Authorization = TestUms.Bearer();

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, caso);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json", caso);
        (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(TestContext.Current.CancellationToken))
            .GetProperty("detail").GetString().Should().NotBeNullOrWhiteSpace(caso);
    }
}
