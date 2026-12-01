using Unimar.Xms.TestSupport;
using Unimar.Xms.Application.Adapters;
using System.Diagnostics.Metrics;
using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Serilog.Events;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Presentation.IntegrationTest.E2E;

/// <summary>
/// El adaptador de eco <c>ECO-TST-00</c> de extremo a extremo con Kafka y SQL Server REALES y el host completo: consume un evento
/// de SIL, lo correlaciona y publica el acuse por outbox y relay. Cubre todos los casos del broker: orden nueva, duplicada, de
/// versión menor, rechazo, contrato ajeno, mensaje envenenado y reintento agotado hacia la DLQ, y el circuito abierto.
/// </summary>
[Collection(BrokerCollection.Name)]
public sealed class EcoDeExtremoAExtremoTest(BrokerEnvironment broker)
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private void Require() => Assert.SkipUnless(broker.IsAvailable, broker.UnavailableReason);

    private static string Header(ConsumeResult<string, byte[]> record, string name) =>
        Encoding.UTF8.GetString(record.Message.Headers.GetLastBytes(name));

    private static JsonElement Body(ConsumeResult<string, byte[]> record) => JsonDocument.Parse(record.Message.Value).RootElement;

    private async Task<OrderCorrelation> CorrelationAsync(string order)
    {
        await using var db = broker.CreateContext();
        var id = OrderId.Create(order).Value;
        return await db.Correlations.AsNoTracking().SingleAsync(c => c.OrderId == id, Cancel);
    }

    /// <summary>Publica un testigo al final y espera su acuse: todo lo anterior de la partición ya se procesó.</summary>
    private async Task DrainAsync()
    {
        var sentinel = Seeds.NewOrderId();
        await broker.PublishAsync(Seeds.Issued(sentinel, 1));
        (await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, sentinel, 1)).Should().HaveCount(1, "el testigo cierra la tanda");
    }

    [Fact]
    public async Task Con_la_base_y_Kafka_reales_arriba_la_sonda_de_disponibilidad_responde_200()
    {
        Require();
        using var client = broker.Host!.CreateClient();

        var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Cancel);

        ready.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        (await ready.Content.ReadAsStringAsync(Cancel)).Should().Contain("\"ok\"");
    }

    [Fact]
    public async Task Una_orden_nueva_se_correlaciona_y_publica_el_acuse_con_el_codigo_del_adaptador_y_el_localizador_adoptado()
    {
        Require();
        var order = Seeds.NewOrderId();
        await broker.PublishAsync(Seeds.Issued(order, 1) with { TransactionId = "TX-2026-E2EE2E01" });

        var acks = await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 1);

        var ack = acks.Should().ContainSingle().Subject;
        Header(ack, "ce_type").Should().Be(TmsOrderAcknowledgementContract.AcceptedType);
        Header(ack, "ce_source").Should().Be("xms");
        Header(ack, "unimar.adapter.code").Should().Be("ECO-TST-00");
        Header(ack, "unimar.adapter.family").Should().Be("ECO-TST");
        Header(ack, "unimar.adapter.system").Should().Be("ECO");
        Header(ack, "unimar.transaction.id").Should().Be("TX-2026-E2EE2E01");
        Header(ack, "baggage").Should().Contain("unimar.transaction.id=TX-2026-E2EE2E01");
        Header(ack, "traceparent").Should().NotBeNullOrEmpty();
        var body = Body(ack);
        body.GetProperty("externalReference").GetString().Should().Be($"ECO-{order}-{Seeds.Version(1)}");
        body.GetProperty("result").GetString().Should().Be("ACCEPTED");
        body.GetProperty("dispatchId").GetGuid().ToString("D").Should().Be(ack.Message.Key, "ADR-0304 D2.1: el acuse se correlaciona por el ce_id del envío");
        body.GetProperty("targetSystem").GetProperty("code").GetString().Should().Be("ECO_TEST");

        var row = await CorrelationAsync(order);
        row.Status.Should().Be(CorrelationStatus.Accepted);
        row.OrtNumber.Should().Be($"ECO-{order}-{Seeds.Version(1)}");
        row.TransactionId.Value.Should().Be("TX-2026-E2EE2E01");
        row.Adapter.ToString().Should().Be("ECO-TST-00");
        row.ErpCodigo!.Value.Should().Be("ERP-" + order[^8..]);
    }

    [Fact]
    public async Task Sin_localizador_en_la_entrada_XMS_acuna_uno_valido_y_lo_propaga()
    {
        Require();
        var order = Seeds.NewOrderId();
        await broker.PublishAsync(Seeds.Issued(order, 1));

        var ack = (await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 1)).Should().ContainSingle().Subject;

        Header(ack, "unimar.transaction.id").Should().MatchRegex("^TX-[0-9]{4}-[0-9A-Z]{8}$");
        (await CorrelationAsync(order)).TransactionId.Value.Should().Be(Header(ack, "unimar.transaction.id"));
    }

    [Fact]
    public async Task La_reentrega_con_el_mismo_ce_id_no_repite_el_efecto_ni_el_acuse()
    {
        Require();
        var order = Seeds.NewOrderId();
        var first = await broker.PublishAsync(Seeds.Issued(order, 1));
        await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 1);

        await broker.PublishAsync(Seeds.Issued(order, 1) with { MessageId = first });
        await DrainAsync();

        broker.ReadUntilEnd(TmsOrderAcknowledgementContract.Topic, order).Should().HaveCount(1, "el inbox deduplica por ce_id");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Una_version_igual_o_menor_a_la_aplicada_se_descarta_sin_acuse(long version)
    {
        Require();
        var order = Seeds.NewOrderId();
        await broker.PublishAsync(Seeds.Issued(order, 2));
        await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 1);

        await broker.PublishAsync(Seeds.Issued(order, version));
        await DrainAsync();

        broker.ReadUntilEnd(TmsOrderAcknowledgementContract.Topic, order).Should().HaveCount(1);
        (await CorrelationAsync(order)).LastVersion.Value.Should().Be(Seeds.Version(2));
    }

    [Fact]
    public async Task Una_version_posterior_actualiza_la_correlacion_y_publica_otro_acuse()
    {
        Require();
        var order = Seeds.NewOrderId();
        await broker.PublishAsync(Seeds.Issued(order, 1));
        await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 1);

        await broker.PublishAsync(Seeds.Issued(order, 2));

        var acks = await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 2);
        acks.Should().HaveCount(2);
        Body(acks[1]).GetProperty("externalReference").GetString().Should().EndWith($"-{Seeds.Version(2)}");
        (await CorrelationAsync(order)).LastVersion.Value.Should().Be(Seeds.Version(2));
    }

    [Theory]
    [InlineData("reject", "provider.rejected", "provider")]
    [InlineData("modo-que-no-existe", "echo.mode.invalid", "xms-validation")]
    public async Task Un_rechazo_se_publica_como_rechazada_y_no_se_reintenta(string mode, string reasonCode, string origin)
    {
        Require();
        var order = Seeds.NewOrderId();
        await broker.PublishAsync(Seeds.Issued(order, 1, mode));

        var ack = (await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 1)).Should().ContainSingle().Subject;

        Header(ack, "ce_type").Should().Be(TmsOrderAcknowledgementContract.RejectedType);
        Body(ack).GetProperty("reasonCode").GetString().Should().Be(reasonCode);
        Body(ack).GetProperty("result").GetString().Should().Be("REJECTED", $"rechaza {origin}");
        Body(ack).GetProperty("reason").GetString().Should().NotBeNullOrWhiteSpace();
        var row = await CorrelationAsync(order);
        row.Status.Should().Be(CorrelationStatus.Rejected);
        row.RejectionCode.Should().Be(reasonCode);
    }

    [Fact]
    public async Task Un_contrato_ajeno_se_ignora_y_se_confirma_sin_DLQ_y_la_particion_sigue()
    {
        Require();
        var order = Seeds.NewOrderId();
        await broker.PublishAsync(Seeds.Foreign(order));
        await DrainAsync();

        broker.ReadUntilEnd(BrokerEnvironment.DeadLetterTopic, order).Should().BeEmpty();
        broker.ReadUntilEnd(TmsOrderAcknowledgementContract.Topic, order).Should().BeEmpty();
    }

    [Fact]
    public async Task Un_mensaje_envenenado_va_a_la_DLQ_con_su_motivo_sin_bloquear_la_particion()
    {
        Require();
        var order = Seeds.NewOrderId();
        await broker.PublishAsync(Seeds.Poison(order));
        await DrainAsync();

        var dead = (await broker.ReadAsync(BrokerEnvironment.DeadLetterTopic, order, 1)).Should().ContainSingle().Subject;

        Header(dead, "unimar.dlq.group").Should().Be("xms-eco-tst-00");
        Header(dead, "unimar.dlq.error").Should().NotBeNullOrEmpty();
        Header(dead, "unimar.dlq.source-topic").Should().Be(ServiceOrderSentContract.Topic);
    }

    [Fact]
    public async Task Un_fallo_de_la_orden_se_reintenta_en_sitio_y_agotado_el_techo_va_a_la_DLQ()
    {
        Require();
        var order = Seeds.NewOrderId();
        await broker.PublishAsync(Seeds.Issued(order, 1, "fail"));
        await DrainAsync();

        var dead = (await broker.ReadAsync(BrokerEnvironment.DeadLetterTopic, order, 1)).Should().ContainSingle().Subject;

        Header(dead, "unimar.dlq.attempts").Should().Be("4", "la ejecución inicial y tres reintentos en sitio (D-008)");
        await FailedAckAsync(order, "xms.delivery.exhausted");
    }

    [Fact]
    public async Task Un_mensaje_sin_orden_valida_es_permanente_y_va_a_la_DLQ_sin_reintentos()
    {
        Require();
        var order = Seeds.NewOrderId();
        var invalid = Seeds.Issued(order, 1) with { Body = SilPhoto.Json(SilPhoto.Build(new SilPhotoSpec { OrderId = " ", Target = AdapterCatalog.EchoTestSystem })) };
        await broker.PublishAsync(invalid);
        await DrainAsync();

        var dead = (await broker.ReadAsync(BrokerEnvironment.DeadLetterTopic, order, 1)).Should().ContainSingle().Subject;

        Header(dead, "unimar.dlq.attempts").Should().Be("1");
        await FailedAckAsync(order, "xms.delivery.permanent");
    }

    /// <summary>D-057: antes de la DLQ sale un único acuse failed con su causa.</summary>
    private async Task FailedAckAsync(string order, string reasonCode)
    {
        var ack = (await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 1)).Should().ContainSingle().Subject;
        Header(ack, "ce_type").Should().Be(TmsOrderAcknowledgementContract.FailedType);
        Body(ack).GetProperty("result").GetString().Should().Be("FAILED");
        Body(ack).GetProperty("reasonCode").GetString().Should().Be(reasonCode);
        broker.ReadUntilEnd(TmsOrderAcknowledgementContract.Topic, order).Should().ContainSingle("un solo acuse terminal por envío (ADR-0304 D2)");
    }

    [Fact]
    public async Task Con_el_tercero_caido_el_circuito_se_abre_y_la_orden_va_a_la_DLQ_como_fallo_de_infraestructura()
    {
        Require();
        var opened = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Name == ResilienceMetrics.CircuitOpenedName)
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>(OnMeasurement);
#pragma warning disable S107 // La forma de MeasurementCallback<T> la impone la BCL: 4 parámetros.
        void OnMeasurement(Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state) =>
            Interlocked.Add(ref opened, (int)value);
#pragma warning restore S107
        listener.Start();
        var order = Seeds.NewOrderId();
        await Task.Delay(TimeSpan.FromMilliseconds(1500), Cancel);   // la ventana de muestreo del circuito (1 s) olvida las llamadas sanas de las demás pruebas
        await broker.PublishAsync(Seeds.Issued(order, 1, "unavailable"));
        await DrainAsync();

        var dead = (await broker.ReadAsync(BrokerEnvironment.DeadLetterTopic, order, 1)).Should().ContainSingle().Subject;

        Header(dead, "unimar.dlq.error-type").Should().Contain("InfrastructureFailureLimitExceeded");
        opened.Should().BeGreaterThan(0, "el circuit breaker del adaptador se abrió (unimar.resilience.circuit.opened)");
        await FailedAckAsync(order, "xms.delivery.exhausted");
    }

    [Fact]
    public async Task El_rastro_se_filtra_por_codigo_exacto_por_familia_y_por_sistema()
    {
        Require();
        broker.Host!.Sink.Clear();
        var order = Seeds.NewOrderId();
        await broker.PublishAsync(Seeds.Issued(order, 1));
        await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 1);

        var events = broker.Host.Sink.Events.Where(e => e.RenderMessage().Contains(order, StringComparison.Ordinal)).ToList();

        events.Should().NotBeEmpty();
        Scalar(events, "adapterCode").Should().Contain("ECO-TST-00");
        Scalar(events, "adapterFamily").Should().Contain("ECO-TST");
        Scalar(events, "adapterSystem").Should().Contain("ECO");
        events.Where(e => Scalar([e], "adapterCode").Any(code => code.StartsWith("ECO-TST", StringComparison.Ordinal))).Should().NotBeEmpty("filtro por prefijo");
        AdapterAttributes.Code.Should().Be("unimar.adapter.code");
    }

    private static IReadOnlyList<string> Scalar(IEnumerable<LogEvent> events, string property) =>
        [.. events.Where(e => e.Properties.ContainsKey(property)).Select(e => ((ScalarValue)e.Properties[property]).Value?.ToString() ?? string.Empty)];
}
