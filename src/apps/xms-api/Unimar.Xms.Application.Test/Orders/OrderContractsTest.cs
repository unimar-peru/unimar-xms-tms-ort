using System.Text.Json;
using FluentAssertions;
using Unimar.Shells.Net.Messaging;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Test.Support;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Application.Test.Orders;

public sealed class OrderContractsTest
{
    private static readonly OrderReceiptContext Context = new(Samples.Eco, Samples.Tx, Guid.Parse("11111111-1111-1111-1111-111111111111"));

    [Fact]
    public void Un_mensaje_valido_se_convierte_en_solicitud_con_el_adaptador_el_localizador_y_el_envio()
    {
        var message = SentMessages.Sent(new() { OrderId = "ORD-7", RequestVersion = 3, Sequence = 2, Code = "OS-00012-01-03" });

        var request = OrderRequestFactory.Create(message, Context);

        request.IsSuccess.Should().BeTrue();
        request.Value.Adapter.Should().Be(Samples.Eco);
        request.Value.Receipt.OrderId.Value.Should().Be("ORD-7");
        request.Value.Receipt.Version.Value.Should().Be(3_000_002);
        request.Value.Receipt.ErpCodigo!.Value.Should().Be("OS-00012-01-03");
        request.Value.Receipt.TransactionId.Should().Be(Samples.Tx);
        request.Value.Action.Should().Be(OrderAction.Upsert);
        request.Value.MessageId.Should().Be(Context.MessageId);
        request.Value.Dispatch.Should().Be(new DispatchReference(Context.MessageId, "ECO_TEST", SentMessages.TargetMdmId, "OS-00012-01-03"));
    }

    [Fact]
    public void A_igual_version_de_la_solicitud_manda_el_envio_posterior_y_la_version_de_la_solicitud_manda_sobre_el_envio()
    {
        static long Version(int request, int sequence) =>
            OrderRequestFactory.Create(SentMessages.Sent(new() { RequestVersion = request, Sequence = sequence }), Context).Value.Receipt.Version.Value;

        Version(4, 2).Should().BeGreaterThan(Version(4, 1));
        Version(5, 1).Should().BeGreaterThan(Version(4, 999_999));
    }

    [Fact]
    public void El_numero_ERP_es_opcional_en_el_nucleo()
    {
        OrderRequestFactory.Create(SentMessages.Sent(new() { Code = null }), Context).Value.Receipt.ErpCodigo.Should().BeNull();
    }

    public static TheoryData<string, string> InvalidMessages => new()
    {
        { "orden-vacia", "order.id.invalid" },
        { "version-cero", "order.version.invalid" },
        { "erp-en-blanco", "erp.codigo.invalid" },
        { "sin-envio", "service-order-sent.incomplete" },
        { "envio-fuera-de-rango", "service-order-sent.dispatch.sequence" },
        { "otra-version-del-cuerpo", "service-order-sent.schema" },
    };

    [Theory]
    [MemberData(nameof(InvalidMessages))]
    public void Un_mensaje_invalido_devuelve_el_primer_error(string caso, string code)
    {
        var message = caso switch
        {
            "orden-vacia" => SentMessages.Sent(new() { OrderId = string.Empty }),
            "version-cero" => SentMessages.Sent(new() { RequestVersion = -1, Sequence = 1 }),
            "erp-en-blanco" => SentMessages.Sent(new() { Code = " " }),
            "sin-envio" => SentMessages.Sent(new() { Target = null }),
            "envio-fuera-de-rango" => SentMessages.Sent(new() { Sequence = 1_000_000 }),
            _ => SentMessages.Sent() with { SchemaVersion = 2 },
        };

        var request = OrderRequestFactory.Create(message, Context);

        request.IsFailure.Should().BeTrue();
        request.Error.Code.Should().Be(code);
    }

    [Fact]
    public void Los_ce_type_de_entrada_y_de_salida_siguen_la_convencion_de_ADR_0249()
    {
        ServiceOrderSentContract.Topic.Should().Be("sil.job.event");
        ServiceOrderSentContract.EventType.Should().Be("sil.job.service-order-sent");
        TmsOrderAcknowledgementContract.Topic.Should().Be("xms.tms-order.event");
        TmsOrderAcknowledgementContract.AcceptedType.Should().Be("xms.tms-order.accepted");
        TmsOrderAcknowledgementContract.RejectedType.Should().Be("xms.tms-order.rejected");
        TmsOrderAcknowledgementContract.FailedType.Should().Be("xms.tms-order.failed");
        TmsOrderAcknowledgementContract.CancelledType.Should().Be("xms.tms-order.cancelled");
    }

    [Fact]
    public void El_evento_de_SIL_se_lee_como_lector_tolerante_y_la_foto_conserva_todo_lo_que_trae()
    {
        var message = SentMessages.Sent(new() { Extra = ",\"campoNuevo\":{\"echo\":{\"mode\":\"reject\"}}" });

        var photo = message.Photo();

        photo.GetProperty("job").GetProperty("campoNuevo").GetProperty("echo").GetProperty("mode").GetString().Should().Be("reject");
        photo.GetProperty("sentOrder").GetProperty("code").GetString().Should().Be("ERP-1");
        photo.GetProperty("dispatch").GetProperty("targetSystem").GetProperty("code").GetString().Should().Be("ECO_TEST");
    }

    [Fact]
    public void El_correo_de_quien_transfiere_llega_a_la_solicitud_y_queda_fuera_de_la_foto_que_se_guarda()
    {
        var message = SentMessages.Sent(new() { SenderEmail = "\"maria.quispe@unimar.example\"" });

        var request = OrderRequestFactory.Create(message, Context).Value;

        request.SenderEmail.Should().Be("maria.quispe@unimar.example");
        request.Data!.Value.GetRawText().Should().NotContain("maria.quispe").And.NotContain("senderEmail");
        request.Data!.Value.GetProperty("dispatch").GetProperty("sequence").GetInt32().Should().Be(1, "lo demás del envío sigue en la foto");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    public void Un_evento_sin_el_correo_de_quien_transfiere_se_sigue_leyendo(string? json)
    {
        var request = OrderRequestFactory.Create(SentMessages.Sent(new() { SenderEmail = json }), Context);

        request.IsSuccess.Should().BeTrue();
        request.Value.SenderEmail.Should().BeNull();
    }

    private static DispatchReference Dispatch => Samples.Request().Dispatch!;

    [Fact]
    public void El_acuse_aceptado_lleva_el_envio_el_sistema_destino_el_numero_ERP_y_la_ORT()
    {
        var now = new DateTimeOffset(2026, 11, 17, 10, 0, 0, TimeSpan.Zero);

        var ack = TmsOrderAcknowledgementFactory.From(Dispatch, new OrderAccepted("ORT-5"), now);

        var accepted = ack.Should().BeOfType<TmsOrderAccepted>().Subject;
        accepted.SchemaVersion.Should().Be(1);
        accepted.Result.Should().Be("ACCEPTED");
        accepted.DispatchId.Should().Be(Samples.DispatchId);
        accepted.TargetSystem.Should().Be(new TmsOrderTarget("ECO_TEST", Guid.Parse("0193b500-7c2e-7a10-8b3c-4d5e6f708501")));
        accepted.ServiceOrderCode.Should().Be("ERP-1");
        accepted.ExternalReference.Should().Be("ORT-5");
        accepted.ReasonCode.Should().BeNull();
        accepted.Reason.Should().BeNull();
        accepted.OccurredAt.Should().Be(now);
    }

    [Fact]
    public void El_rechazo_lleva_el_codigo_del_primer_error_y_un_motivo_que_reune_todos_en_una_linea()
    {
        var summary = new Error("a.1", "Uno; Dos", "campoUno") { Findings = [new Error("a.1", "Uno", "campoUno"), new Error("a.2", "Dos\nsalto")] };

        var ack = TmsOrderAcknowledgementFactory.From(Dispatch, OrderRejected.From(summary, RejectionOrigin.XmsHomologation), DateTimeOffset.UnixEpoch);

        var rejected = ack.Should().BeOfType<TmsOrderRejected>().Subject;
        rejected.Result.Should().Be("REJECTED");
        rejected.ReasonCode.Should().Be("a.1");
        rejected.Reason.Should().Be("a.1: Uno (campoUno); a.2: Dos salto");
        rejected.ExternalReference.Should().BeNull();
    }

    [Fact]
    public void Un_rechazo_simple_lleva_su_motivo_y_todo_se_acota_a_los_largos_del_contrato()
    {
        var ack = TmsOrderAcknowledgementFactory.From(Dispatch, new OrderRejected(new string('c', 80), new string('m', 900), RejectionOrigin.Provider), DateTimeOffset.UnixEpoch);

        ack.ReasonCode.Should().HaveLength(60);
        ack.Reason.Should().HaveLength(500);
        TmsOrderAcknowledgementFactory.From(Dispatch, new OrderAccepted(new string('o', 70)), DateTimeOffset.UnixEpoch).ExternalReference.Should().HaveLength(60);
        TmsOrderAcknowledgementFactory.Sanitized("  ").Should().BeNull();
    }

    [Theory]
    [InlineData(true, "xms.delivery.permanent")]
    [InlineData(false, "xms.delivery.exhausted")]
    public void El_acuse_failed_dice_si_la_entrega_es_permanente_o_agoto_los_reintentos(bool permanent, string code)
    {
        var failed = TmsOrderAcknowledgementFactory.Failed(Dispatch, permanent, DateTimeOffset.UnixEpoch);

        failed.Result.Should().Be("FAILED");
        failed.ReasonCode.Should().Be(code);
        failed.Reason.Should().NotBeNullOrWhiteSpace();
        failed.ExternalReference.Should().BeNull();
    }

    [Fact]
    public void El_acuse_cancelled_lleva_la_ORT_y_ningun_motivo()
    {
        var cancelled = TmsOrderAcknowledgementFactory.Cancelled(Dispatch, "ORT-9", DateTimeOffset.UnixEpoch);

        cancelled.Result.Should().Be("CANCELLED");
        cancelled.ExternalReference.Should().Be("ORT-9");
        cancelled.ReasonCode.Should().BeNull();
    }

    [Fact]
    public void Un_rechazo_sin_lista_informa_un_unico_error_con_su_codigo_y_motivo()
    {
        var rejected = new OrderRejected("x.y", "motivo", RejectionOrigin.Provider);

        rejected.Errors.Should().ContainSingle().Which.Should().Be(new Error("x.y", "motivo"));
        TmsOrderAcknowledgementFactory.From(Dispatch, rejected, DateTimeOffset.UnixEpoch).Reason.Should().Be("motivo");
    }

    [Fact]
    public void El_envio_de_un_mensaje_para_su_acuse_failed_sale_aunque_la_orden_no_sea_valida()
    {
        var id = Guid.NewGuid();

        OrderRequestFactory.DispatchOf(SentMessages.Sent(new() { OrderId = string.Empty, Code = "OS-1" }), id)
            .Should().Be(new DispatchReference(id, "ECO_TEST", SentMessages.TargetMdmId, "OS-1"));
        OrderRequestFactory.DispatchOf(SentMessages.Sent(new() { Target = null }), id).Should().BeNull();
    }

    [Fact]
    public void Un_desenlace_desconocido_no_se_traduce()
    {
        FluentActions.Invoking(() => TmsOrderAcknowledgementFactory.From(Dispatch, new UnknownOutcome(), DateTimeOffset.UnixEpoch))
            .Should().Throw<ArgumentOutOfRangeException>();
    }

    private sealed class UnknownOutcome : IOrderOutcome
    {
        public string Label => "unknown";
    }
}
