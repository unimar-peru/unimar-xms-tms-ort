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
/// C-10: LOGAWARE devuelve el n.° de ORT en la raíz de la aceptación, como <c>ortNumero</c> (respuesta real de UNITST del 2026-12-22; el
/// Swagger solo documenta <c>{"isSuccess": true}</c>). La pasarela lee ese campo y ningún otro; sin él, acepta con ORT nula.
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
    [InlineData("""{"errors":[],"ortNumero":"2026120009","isSuccess":true}""", "2026120009")]
    [InlineData("""{"errors":[],"ortNumero":2026120009,"isSuccess":true}""", "2026120009")]
    [InlineData("""{"errors":[],"ortNumero":" 2026120009 ","isSuccess":true}""", "2026120009")]
    public async Task El_numero_se_lee_de_ortNumero_en_la_raiz(string reply, string expected)
    {
        var (outcome, _) = await RunAsync(reply);

        outcome.Should().BeOfType<OrderAccepted>().Which.OrtNumber.Should().Be(expected);
    }

    [Theory]
    [InlineData("""{"isSuccess":true}""")]
    [InlineData("""{"errors":[],"ortNumero":null,"isSuccess":true}""")]
    [InlineData("""{"errors":[],"ortNumero":" ","isSuccess":true}""")]
    [InlineData("""{"errors":[],"ortNumero":{},"isSuccess":true}""")]
    [InlineData("""{"errors":[],"data":"Orden registrada","isSuccess":true}""")]
    [InlineData("""{"errors":[],"data":{"numero":"ORT0000009"},"isSuccess":true}""")]
    [InlineData("""{"errors":[],"numero":"ORT0000005","isSuccess":true}""")]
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
