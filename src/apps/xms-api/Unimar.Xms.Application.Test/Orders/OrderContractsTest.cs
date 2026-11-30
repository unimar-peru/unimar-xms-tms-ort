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
    public void Un_mensaje_valido_se_convierte_en_solicitud_con_el_adaptador_y_el_localizador_del_consumo()
    {
        var message = new SilOrderIssued("ORD-7", 3) { ErpCodigo = "ERP-7" };

        var request = OrderRequestFactory.Create(message, OrderAction.Upsert, Context);

        request.IsSuccess.Should().BeTrue();
        request.Value.Adapter.Should().Be(Samples.Eco);
        request.Value.Receipt.OrderId.Value.Should().Be("ORD-7");
        request.Value.Receipt.Version.Value.Should().Be(3);
        request.Value.Receipt.ErpCodigo!.Value.Should().Be("ERP-7");
        request.Value.Receipt.TransactionId.Should().Be(Samples.Tx);
        request.Value.Action.Should().Be(OrderAction.Upsert);
    }

    [Fact]
    public void El_erpCodigo_es_opcional()
    {
        OrderRequestFactory.Create(new SilOrderCancelled("ORD-7", 2), OrderAction.Cancel, Context).Value.Receipt.ErpCodigo.Should().BeNull();
    }

    public static TheoryData<SilOrderIssued, string> InvalidMessages => new()
    {
        { new SilOrderIssued(string.Empty, 1), "order.id.invalid" },
        { new SilOrderIssued("ORD-1", 0), "order.version.invalid" },
        { new SilOrderIssued("ORD-1", 1) { ErpCodigo = " " }, "erp.codigo.invalid" },
    };

    [Theory]
    [MemberData(nameof(InvalidMessages))]
    public void Un_mensaje_invalido_devuelve_el_primer_error(SilOrderIssued message, string code)
    {
        var request = OrderRequestFactory.Create(message, OrderAction.Upsert, Context);

        request.IsFailure.Should().BeTrue();
        request.Error.Code.Should().Be(code);
    }

    [Fact]
    public void Los_ce_type_de_entrada_y_de_salida_siguen_la_convencion_de_ADR_0249()
    {
        SilOrderSubscriptions.Topic.Should().Be("sil.solicitud.evento");
        SilOrderSubscriptions.IssuedType.Should().Be("sil.solicitud.orden-transporte-emitida");
        SilOrderSubscriptions.CancelledType.Should().Be("sil.solicitud.orden-transporte-anulada");
        OrderDeliveryContract.Topic.Should().Be("xms.entrega-orden-transporte.evento");
        OrderDeliveryContract.AcceptedType.Should().Be("xms.entrega-orden-transporte.aceptada");
        OrderDeliveryContract.RejectedType.Should().Be("xms.entrega-orden-transporte.rechazada");
    }

    [Fact]
    public void El_evento_de_SIL_se_lee_como_lector_tolerante_y_conserva_los_datos()
    {
        const string json = """{"orderId":"ORD-1","version":2,"erpCodigo":"E1","data":{"echo":{"mode":"reject"}},"campoNuevo":true}""";

        var message = JsonSerializer.Deserialize<SilOrderIssued>(json, IntegrationMessageRegistry.SerializerOptions)!;

        message.OrderId.Should().Be("ORD-1");
        message.Version.Should().Be(2);
        message.Data!.Value.GetProperty("echo").GetProperty("mode").GetString().Should().Be("reject");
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
