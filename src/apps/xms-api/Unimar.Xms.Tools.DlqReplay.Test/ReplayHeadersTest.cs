using System.Text;
using FluentAssertions;
using Unimar.Xms.Tools.DlqReplay.Replay;

namespace Unimar.Xms.Tools.DlqReplay.Test;

public sealed class ReplayHeadersTest
{
    private static readonly ReplayRun Run = new("abc123def456", new FixedClock(new DateTimeOffset(2026, 11, 18, 15, 30, 5, 123, TimeSpan.FromHours(-5))));

    [Fact]
    public void Conserva_la_clave_el_cuerpo_y_todas_las_cabeceras_de_la_orden_con_sus_bytes_y_su_orden()
    {
        var letter = Letters.Valid("ORD-1");

        var message = ReplayHeaders.Build(letter, Run);

        message.Key.Should().Equal(letter.Key);
        message.Value.Should().Equal(letter.Value);
        var original = letter.Headers.Where(h => !h.Name.StartsWith("unimar.dlq.", StringComparison.Ordinal)).ToList();
        message.Headers.Take(original.Count).Select(h => h.Name).Should().Equal(original.Select(h => h.Name));
        message.Headers.Take(original.Count).Select(h => h.Value).Should().BeEquivalentTo(original.Select(h => h.Value), o => o.WithStrictOrdering());
        message.Headers.Single(h => h.Name == "ce_id").Value.Should().Equal(Letters.Bytes("11111111-1111-1111-1111-111111111111"));
        message.Headers.Single(h => h.Name == "bin").Value.Should().Equal(0xFF, 0x00, 0xFE);
        message.Headers.Should().Contain(h => h.Name == "traceparent").And.Contain(h => h.Name == "baggage").And.Contain(h => h.Name == "ce_type");
    }

    [Fact]
    public void Quita_solo_las_cabeceras_del_fallo_de_la_cola_de_errores()
    {
        var message = ReplayHeaders.Build(Letters.Valid(), Run);

        message.Headers.Should().NotContain(h => h.Name.StartsWith("unimar.dlq.", StringComparison.Ordinal));
    }

    [Fact]
    public void Anade_la_marca_xms_replay_con_la_ejecucion_la_hora_UTC_y_la_posicion_de_origen()
    {
        var message = ReplayHeaders.Build(Letters.Valid(offset: 42), Run);

        var mark = Encoding.UTF8.GetString(message.Headers.Single(h => h.Name == "xms-replay").Value);
        mark.Should().Be("run=abc123def456;at=2026-11-18T20:30:05.123Z;dlq=dlq.xms-lgw-ort-06[0]@42");
        message.Headers[^1].Name.Should().Be("xms-replay", "va al final, tras las cabeceras de la orden");
    }

    [Fact]
    public void Una_repeticion_previa_se_conserva_y_se_suma_la_nueva()
    {
        var previous = new MessageHeader("xms-replay", Letters.Bytes("run=anterior;at=x;dlq=y"));
        var letter = Letters.Valid();
        letter = letter with { Headers = [.. letter.Headers, previous] };

        var message = ReplayHeaders.Build(letter, Run);

        message.Headers.Where(h => h.Name == "xms-replay").Should().HaveCount(2);
    }

    [Fact]
    public void El_localizador_sale_del_baggage_de_la_cabecera_propia_o_es_nulo()
    {
        ReplayHeaders.TransactionId(Letters.Valid()).Should().Be("TX-2026-AAAA0001");

        var own = Letters.Valid() with { Headers = [new MessageHeader("unimar.transaction.id", Letters.Bytes("TX-2026-OWN00001"))] };
        ReplayHeaders.TransactionId(own).Should().Be("TX-2026-OWN00001");

        var composite = Letters.Valid() with { Headers = [new MessageHeader("baggage", Letters.Bytes("otra=1,unimar.transaction.id=TX-2026-BBBB0002;prop=x"))] };
        ReplayHeaders.TransactionId(composite).Should().Be("TX-2026-BBBB0002");

        ReplayHeaders.TransactionId(Letters.Valid() with { Headers = [] }).Should().BeNull();
    }
}
