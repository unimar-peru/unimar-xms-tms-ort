using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Shells.Net.Sessions;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// C-10: el Swagger documenta la aceptación de ORT-06 como <c>{"isSuccess": true}</c>, sin número. La pasarela acepta con ORT nula y,
/// por si LOGAWARE lo añade, lee el número de <c>data.numero</c>, de <c>data</c> (texto) o de <c>numero</c> en la raíz.
/// </summary>
public sealed class GatewayNumberTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private sealed class FixedReply(string body) : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri? Uri)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static async Task<(IOrderOutcome Outcome, FixedReply Handler)> RunAsync(string reply)
    {
        var options = Samples.Options(o =>
        {
            o.BaseUrl = "https://unimar.example.com/test-api";
            o.LoginUrl = "https://lms.example.com/lms-mobile/api/LoginWebAPI";
        });
        var runtime = new LogawareRuntime(Samples.Adapter, options, TimeSpan.FromSeconds(5));
        var handler = new FixedReply(reply);
        var transport = new LogawareTransport(new HttpClient(handler), runtime.CallTimeout);
        var provider = new ServiceCollection().AddSingleton(TimeProvider.System).AddLogawareSession(runtime.Adapter, options).BuildServiceProvider();
        provider.GetRequiredService<LogawareLoginBindings>().Bind(runtime.Adapter.Value, transport, runtime);
        var sessions = provider.GetRequiredService<ISessionTokenProviders>().Get(runtime.Adapter.Value);
        var gateway = new Ort06Gateway(new LogawareApiClient(transport, sessions, runtime), runtime, NullLogger<Ort06Gateway>.Instance);

        var outcome = await gateway.SendAsync(new ProviderCall("TransportOrder-06", "{}"), new ProviderSession("tok"), Cancel);
        return (outcome, handler);
    }

    [Theory]
    [InlineData("""{"errors":[],"data":{"numero":"ORT0000009"},"isSuccess":true}""", "ORT0000009")]
    [InlineData("""{"errors":[],"data":{"numero":2026000123},"isSuccess":true}""", "2026000123")]
    [InlineData("""{"errors":[],"data":"ORT0000007","isSuccess":true}""", "ORT0000007")]
    [InlineData("""{"isSuccess":true,"numero":"ORT0000005"}""", "ORT0000005")]
    [InlineData("""{"errors":[],"data":{"numero":" ORT0000004 "},"isSuccess":true}""", "ORT0000004")]
    public async Task El_numero_se_lee_de_data_numero_si_viene(string reply, string expected)
    {
        var (outcome, _) = await RunAsync(reply);

        outcome.Should().BeOfType<OrderAccepted>().Which.OrtNumber.Should().Be(expected);
    }

    [Theory]
    [InlineData("""{"isSuccess":true}""")]
    [InlineData("""{"errors":[],"data":null,"isSuccess":true}""")]
    [InlineData("""{"errors":[],"data":{"numero":" "},"isSuccess":true}""")]
    [InlineData("""{"errors":[],"data":[],"isSuccess":true}""")]
    public async Task Una_aceptacion_isSuccess_sin_numero_es_aceptacion_con_ORT_nula(string reply)
    {
        var (outcome, _) = await RunAsync(reply);

        outcome.Should().BeOfType<OrderAccepted>().Which.OrtNumber.Should().BeNull();
    }

    [Fact]
    public async Task La_orden_va_por_POST_a_TransportOrder_06_bajo_el_prefijo_de_la_URL_base()
    {
        var (_, handler) = await RunAsync("""{"isSuccess":true}""");

        handler.Requests.Should().Equal((HttpMethod.Post, new Uri("https://unimar.example.com/test-api/api/TransportOrder/TransportOrder-06")));
    }
}
