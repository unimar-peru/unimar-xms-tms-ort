using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Unimar.Xms.Presentation.Endpoints.Health;
using Unimar.Xms.Presentation.IntegrationTest.Support;

namespace Unimar.Xms.Presentation.IntegrationTest.Health;

public sealed class HealthEndpointsTest(XmsApiFactory factory) : IClassFixture<XmsApiFactory>
{
    [Theory]
    [InlineData("/health")]
    [InlineData("/health/ready")]
    public async Task Las_sondas_responden_200_anonimas_con_estado_ok(string path)
    {
        using var client = factory.CreateClient();

        var respuesta = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        respuesta.StatusCode.Should().Be(HttpStatusCode.OK);
        var cuerpo = await respuesta.Content.ReadFromJsonAsync<HealthResponse>(TestContext.Current.CancellationToken);
        cuerpo.Should().Be(new HealthResponse("ok"));
    }

    [Fact]
    public async Task Una_ruta_inexistente_responde_404_como_problem_details()
    {
        using var client = factory.CreateClient();

        var respuesta = await client.GetAsync(new Uri("/no-existe", UriKind.Relative), TestContext.Current.CancellationToken);

        respuesta.StatusCode.Should().Be(HttpStatusCode.NotFound);
        respuesta.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
    }
}
