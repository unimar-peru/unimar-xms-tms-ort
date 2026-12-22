using System.Diagnostics;
using FluentAssertions;
using Serilog.Events;
using Unimar.Xms.Presentation.IntegrationTest.Support;
using Unimar.Xms.Presentation.Observability;

namespace Unimar.Xms.Presentation.IntegrationTest.Observabilidad;

[Collection(RegistroDePeticionesCollection.Name)]
public sealed class TransactionIdTest : IDisposable
{
    private const string Incoming = "TX-2026-ABCD1234";
    private readonly XmsApiFactory _factory;
    private readonly List<Activity> _activities = [];
    private readonly ActivityListener _listener;

    public TransactionIdTest(XmsApiFactory factory)
    {
        _factory = factory;
        _factory.Sink.Clear();
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Microsoft.AspNetCore",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => { lock (_activities) { _activities.Add(activity); } },
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public void Dispose() => _listener.Dispose();

    private async Task<HttpResponseMessage> GetAsync(string path, Action<HttpRequestMessage>? configure = null)
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        configure?.Invoke(request);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static string HeaderOf(HttpResponseMessage response) =>
        response.Headers.GetValues(TransactionLocator.HeaderName).Single();

    private List<LogEvent> TaggedEvents() =>
        [.. _factory.Sink.Events.Where(e => e.Properties.ContainsKey("transactionId"))];

    private Activity ActivityWithTag(string transactionId)
    {
        lock (_activities)
        {
            return _activities.Single(a => (a.GetTagItem(TransactionLocator.TagName) as string) == transactionId);
        }
    }

    [Fact]
    public async Task Crea_un_localizador_valido_solo_si_la_peticion_no_trae_ninguno()
    {
        using var respuesta = await GetAsync(XmsApiFactory.ProbePath);

        TransactionLocator.IsValid(HeaderOf(respuesta)).Should().BeTrue();
    }

    private static string? ParentOf(LogEvent evento) =>
        evento.Properties.TryGetValue("parentTransactionId", out var valor) ? (string?)((ScalarValue)valor).Value : null;

    [Fact]
    public async Task No_adopta_el_localizador_del_baggage_W3C_lo_acuna_y_deja_el_de_fuera_como_padre()
    {
        using var respuesta = await GetAsync(
            XmsApiFactory.ProbePath,
            r => r.Headers.Add("baggage", $"otra=cosa,unimar.transaction.id={Incoming};prop=1"));

        var propio = HeaderOf(respuesta);
        propio.Should().NotBe(Incoming);
        TransactionLocator.IsValid(propio).Should().BeTrue();
        var eventos = TaggedEvents();
        eventos.Should().NotBeEmpty();
        eventos.Should().OnlyContain(e => ((ScalarValue)e.Properties["transactionId"]).Value!.Equals(propio));
        eventos.Should().OnlyContain(e => ParentOf(e) == Incoming);
    }

    [Fact]
    public async Task No_adopta_el_localizador_de_la_cabecera_X_Transaction_Id_y_lo_deja_como_padre()
    {
        using var respuesta = await GetAsync(
            XmsApiFactory.ProbePath, r => r.Headers.Add(TransactionLocator.HeaderName, Incoming));

        HeaderOf(respuesta).Should().NotBe(Incoming);
        TaggedEvents().Should().OnlyContain(e => ParentOf(e) == Incoming);
    }

    [Fact]
    public async Task Con_baggage_y_cabecera_a_la_vez_no_adopta_ninguno_y_el_padre_es_el_del_baggage()
    {
        using var respuesta = await GetAsync(
            XmsApiFactory.ProbePath,
            r =>
            {
                r.Headers.Add("baggage", $"unimar.transaction.id={Incoming}");
                r.Headers.Add(TransactionLocator.HeaderName, "TX-2026-ZZZZ9999");
            });

        HeaderOf(respuesta).Should().NotBe(Incoming).And.NotBe("TX-2026-ZZZZ9999");
        TaggedEvents().Should().OnlyContain(e => ParentOf(e) == Incoming);
    }

    [Fact]
    public async Task Sin_localizador_entrante_no_hay_padre()
    {
        using var respuesta = await GetAsync(XmsApiFactory.ProbePath);

        TaggedEvents().Should().NotBeEmpty().And.OnlyContain(e => ParentOf(e) == null);
    }

    [Theory]
    [InlineData("no-es-un-localizador")]
    [InlineData("TX-2026-ILOU0000")]
    [InlineData("TX-26-ABCD1234")]
    [InlineData("TX-2026-ABCD1234\r\ninyeccion")]
    public async Task Un_localizador_invalido_no_se_adopta_ni_se_registra(string invalid)
    {
        var escaped = Uri.EscapeDataString(invalid);

        using var respuesta = await GetAsync(
            XmsApiFactory.ProbePath, r => r.Headers.Add("baggage", $"unimar.transaction.id={escaped}"));

        var creado = HeaderOf(respuesta);
        TransactionLocator.IsValid(creado).Should().BeTrue();
        creado.Should().NotBe(invalid);
        _factory.Sink.Events.Should().NotContain(e => e.RenderMessage().Contains("inyeccion", StringComparison.Ordinal));
    }

    [Fact]
    public async Task El_localizador_propio_queda_en_la_traza_y_reemplaza_al_baggage_entrante()
    {
        using var respuesta = await GetAsync(
            XmsApiFactory.ProbePath,
            r =>
            {
                r.Headers.Add(TransactionLocator.HeaderName, Incoming);
                r.Headers.Add("baggage", $"unimar.transaction.id={Incoming}");
            });

        var propio = HeaderOf(respuesta);
        var activity = ActivityWithTag(propio);
        activity.GetBaggageItem(TransactionLocator.TagName).Should().Be(propio);
        activity.Baggage.Where(item => item.Key == TransactionLocator.TagName).Select(item => item.Value).Should().Equal(propio);
        activity.GetTagItem("unimar.transaction.parent.id").Should().Be(Incoming);
        respuesta.IsSuccessStatusCode.Should().BeTrue();
    }

    [Fact]
    public async Task El_localizador_va_en_cada_registro_de_la_peticion_incluida_la_linea_de_acceso()
    {
        using var respuesta = await GetAsync(
            XmsApiFactory.ProbePath, r => r.Headers.Add(TransactionLocator.HeaderName, Incoming));

        var eventos = TaggedEvents();
        eventos.Should().Contain(e => e.RenderMessage().Contains("Contacto", StringComparison.Ordinal));
        eventos.Should().Contain(e => e.MessageTemplate.Text.Contains("responded", StringComparison.Ordinal));
        respuesta.IsSuccessStatusCode.Should().BeTrue();
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/health/ready")]
    public async Task La_salud_no_es_una_transaccion_funcional(string path)
    {
        using var respuesta = await GetAsync(path, r => r.Headers.Add(TransactionLocator.HeaderName, Incoming));

        respuesta.Headers.Contains(TransactionLocator.HeaderName).Should().BeFalse();
        TaggedEvents().Should().BeEmpty();
        lock (_activities)
        {
            // El ActivityListener escucha la fuente global «Microsoft.AspNetCore»: también recibe las peticiones de los otros hosts de la serie
            // (E2E, en paralelo). Solo cuentan las de ESTA sonda de salud.
            _activities
                .Where(a => (a.GetTagItem("url.path") as string) == path)
                .Should().NotContain(a => a.GetTagItem(TransactionLocator.TagName) != null);
        }
    }

    [Fact]
    public async Task El_log_no_lleva_PII_ni_credenciales()
    {
        using var respuesta = await GetAsync(XmsApiFactory.ProbePath);

        var contacto = _factory.Sink.Events.Single(e => e.MessageTemplate.Text.StartsWith("Contacto", StringComparison.Ordinal));
        var texto = contacto.RenderMessage();
        texto.Should().NotContain(ProbeStartupFilter.Email).And.NotContain(ProbeStartupFilter.Token);
        texto.Should().Contain(PiiSanitizerEnricher.Redacted);
        respuesta.IsSuccessStatusCode.Should().BeTrue();
    }
}
