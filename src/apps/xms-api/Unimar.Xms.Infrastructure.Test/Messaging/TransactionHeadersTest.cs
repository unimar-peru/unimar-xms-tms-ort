using System.Text;
using Confluent.Kafka;
using FluentAssertions;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Infrastructure.Messaging;

namespace Unimar.Xms.Infrastructure.Test.Messaging;

public sealed class TransactionHeadersTest
{
    private static Headers With(params (string Key, string Value)[] items)
    {
        var headers = new Headers();
        foreach (var (key, value) in items)
        {
            headers.Add(key, Encoding.UTF8.GetBytes(value));
        }

        return headers;
    }

    [Fact]
    public void El_localizador_se_adopta_del_baggage_W3C()
    {
        var headers = With(("baggage", "otra=1, unimar.transaction.id=TX-2026-ABCDEFGH;prop=x ,unimar.adapter.code=ECO-TST-00"));

        TransactionHeaders.Read(headers)!.Value.Should().Be("TX-2026-ABCDEFGH");
    }

    [Fact]
    public void Sin_baggage_se_adopta_la_cabecera_propia()
    {
        TransactionHeaders.Read(With(("unimar.transaction.id", "TX-2026-ZZZZZZZZ")))!.Value.Should().Be("TX-2026-ZZZZZZZZ");
    }

    [Theory]
    [InlineData("baggage", "unimar.transaction.id=nope")]
    [InlineData("baggage", "otra=1")]
    [InlineData("baggage", "")]
    [InlineData("x", "y")]
    public void Sin_un_localizador_valido_no_se_adopta_nada(string key, string value)
    {
        TransactionHeaders.Read(With((key, value))).Should().BeNull();
    }

    [Fact]
    public void Sin_cabeceras_no_hay_localizador()
    {
        TransactionHeaders.Read(null).Should().BeNull();
    }

    [Fact]
    public void El_mensaje_de_salida_lleva_baggage_y_atributos_del_adaptador_y_conserva_el_resto()
    {
        var result = new OrderDeliveryAccepted("ORD-1", 2, "TX-2026-ABCDEFGH")
        {
            AdapterCode = "ECO-TST-00",
            AdapterFamily = "ECO-TST",
            AdapterSystem = "ECO",
            OccurredAt = DateTimeOffset.UnixEpoch,
            OrtNumber = "ORT-1",
        };
        var original = CloudEventEnvelope.Serialize(new Dictionary<string, string> { ["ce_type"] = "xms.entrega-orden-transporte.aceptada" });

        var written = CloudEventEnvelope.Deserialize(TransactionHeaders.Write(original, result));

        written["ce_type"].Should().Be("xms.entrega-orden-transporte.aceptada");
        written["baggage"].Should().Be("unimar.transaction.id=TX-2026-ABCDEFGH,unimar.adapter.code=ECO-TST-00");
        written["unimar.transaction.id"].Should().Be("TX-2026-ABCDEFGH");
        written["unimar.adapter.code"].Should().Be("ECO-TST-00");
        written["unimar.adapter.family"].Should().Be("ECO-TST");
        written["unimar.adapter.system"].Should().Be("ECO");
    }

    [Fact]
    public void Lo_que_se_escribe_se_puede_leer_de_vuelta()
    {
        var result = new OrderDeliveryRejected("ORD-1", 2, "TX-2026-ABCDEFGH")
        {
            AdapterCode = "ECO-TST-00", AdapterFamily = "ECO-TST", AdapterSystem = "ECO", OccurredAt = DateTimeOffset.UnixEpoch, ReasonCode = "x", Reason = "y", Origin = "provider", Errors = [new DeliveryError("x", null, "y")],
        };
        var kafkaHeaders = CloudEventEnvelope.ToKafkaHeaders(CloudEventEnvelope.Deserialize(TransactionHeaders.Write(null, result)));

        TransactionHeaders.Read(kafkaHeaders)!.Value.Should().Be("TX-2026-ABCDEFGH");
    }
}
