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
        OrderDeliveryContract.Topic.Should().Be("xms.entrega-orden-transporte.evento");
        OrderDeliveryContract.AcceptedType.Should().Be("xms.entrega-orden-transporte.aceptada");
        OrderDeliveryContract.RejectedType.Should().Be("xms.entrega-orden-transporte.rechazada");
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
    public void El_acuse_lleva_el_codigo_la_familia_y_el_sistema_del_adaptador()
    {
        var now = new DateTimeOffset(2026, 11, 17, 10, 0, 0, TimeSpan.Zero);

        var delivery = OrderDeliveryFactory.From(Samples.Request(), new OrderAccepted("ORT-5"), now);

        var accepted = delivery.Should().BeOfType<OrderDeliveryAccepted>().Subject;
        accepted.OrtNumber.Should().Be("ORT-5");
        accepted.AdapterCode.Should().Be("ECO-TST-00");
        accepted.AdapterFamily.Should().Be("ECO-TST");
        accepted.AdapterSystem.Should().Be("ECO");
        accepted.TransactionId.Should().Be(Samples.Tx.Value);
        accepted.ErpCodigo.Should().Be("ERP-1");
        accepted.OccurredAt.Should().Be(now);
    }

    [Fact]
    public void El_rechazo_lleva_el_motivo()
    {
        var delivery = OrderDeliveryFactory.From(Samples.Request(erp: null), new OrderRejected("x.y", "motivo", RejectionOrigin.XmsValidation), DateTimeOffset.UnixEpoch);

        var rejected = delivery.Should().BeOfType<OrderDeliveryRejected>().Subject;
        rejected.ReasonCode.Should().Be("x.y");
        rejected.Reason.Should().Be("motivo");
        rejected.ErpCodigo.Should().BeNull();
    }

    [Fact]
    public void El_rechazo_lleva_el_origen_y_todos_los_errores_y_conserva_codigo_y_motivo()
    {
        var summary = new Error("a.1", "Uno; Dos", "campoUno") { Findings = [new Error("a.1", "Uno", "campoUno"), new Error("a.2", "Dos")] };

        var delivery = OrderDeliveryFactory.From(Samples.Request(), OrderRejected.From(summary, RejectionOrigin.XmsHomologation), DateTimeOffset.UnixEpoch);

        var rejected = delivery.Should().BeOfType<OrderDeliveryRejected>().Subject;
        rejected.Origin.Should().Be("xms-homologation");
        rejected.Errors.Should().Equal(new DeliveryError("a.1", "campoUno", "Uno"), new DeliveryError("a.2", null, "Dos"));
        rejected.ReasonCode.Should().Be("a.1");
        rejected.Reason.Should().Be("Uno; Dos");
    }

    [Fact]
    public void Un_rechazo_sin_lista_informa_un_unico_error_con_su_codigo_y_motivo()
    {
        var rejected = new OrderRejected("x.y", "motivo", RejectionOrigin.Provider);

        rejected.Errors.Should().ContainSingle().Which.Should().Be(new Error("x.y", "motivo"));
        OrderDeliveryFactory.From(Samples.Request(), rejected, DateTimeOffset.UnixEpoch)
            .Should().BeOfType<OrderDeliveryRejected>().Which.Origin.Should().Be("provider");
    }

    [Fact]
    public void Un_desenlace_desconocido_no_se_traduce()
    {
        FluentActions.Invoking(() => OrderDeliveryFactory.From(Samples.Request(), new UnknownOutcome(), DateTimeOffset.UnixEpoch))
            .Should().Throw<ArgumentOutOfRangeException>();
    }

    private sealed class UnknownOutcome : IOrderOutcome
    {
        public string Label => "unknown";
    }
}
