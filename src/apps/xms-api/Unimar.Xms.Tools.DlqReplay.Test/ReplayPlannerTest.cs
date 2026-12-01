using FluentAssertions;
using Unimar.Xms.Tools.DlqReplay.Replay;

namespace Unimar.Xms.Tools.DlqReplay.Test;

public sealed class ReplayPlannerTest
{
    private static readonly ReplayFilter Any = new();

    private static ReplayFilter Set(IEnumerable<string>? orders = null, IEnumerable<string>? erp = null) =>
        new() { Orders = new HashSet<string>(orders ?? []), ErpCodes = new HashSet<string>(erp ?? []) };

    [Fact]
    public void Una_orden_valida_se_repite_hacia_el_topic_de_origen_con_su_orden_y_erpCodigo()
    {
        var decision = ReplayPlanner.Decide(Letters.Valid("ORD-9", erp: "ERP-9"), Any);

        decision.Replay.Should().BeTrue();
        decision.Destination.Should().Be("sil.job.event");
        decision.OrderId.Should().Be("ORD-9");
        decision.ErpCode.Should().Be("ERP-9");
    }

    [Fact]
    public void El_filtro_por_orden_deja_pasar_solo_esa_clave()
    {
        ReplayPlanner.Decide(Letters.Valid("ORD-1"), Set(orders: ["ORD-1"])).Replay.Should().BeTrue();
        ReplayPlanner.Decide(Letters.Valid("ORD-2"), Set(orders: ["ORD-1"])).Reason.Should().Be(SkipReason.OutsideFilter);
    }

    [Fact]
    public void El_filtro_por_erpCodigo_lee_el_cuerpo_y_omite_lo_que_no_lo_trae_o_es_otro()
    {
        ReplayPlanner.Decide(Letters.Valid(erp: "ERP-A"), Set(erp: ["ERP-A"])).Replay.Should().BeTrue();
        ReplayPlanner.Decide(Letters.Valid(erp: "ERP-B"), Set(erp: ["ERP-A"])).Reason.Should().Be(SkipReason.OutsideFilter);
        ReplayPlanner.Decide(Letters.Valid(erp: null), Set(erp: ["ERP-A"])).Reason.Should().Be(SkipReason.OutsideFilter);
    }

    [Fact]
    public void El_rango_de_offsets_es_inclusivo_en_los_dos_extremos()
    {
        var filter = new ReplayFilter { FromOffset = 5, ToOffset = 7 };

        ReplayPlanner.Decide(Letters.Valid(offset: 4), filter).Reason.Should().Be(SkipReason.OutsideFilter);
        ReplayPlanner.Decide(Letters.Valid(offset: 5), filter).Replay.Should().BeTrue();
        ReplayPlanner.Decide(Letters.Valid(offset: 7), filter).Replay.Should().BeTrue();
        ReplayPlanner.Decide(Letters.Valid(offset: 8), filter).Reason.Should().Be(SkipReason.OutsideFilter);
    }

    [Fact]
    public void El_rango_de_hora_usa_la_marca_del_registro_y_es_inclusivo()
    {
        var filter = new ReplayFilter { From = Letters.Noon, To = Letters.Noon.AddHours(1) };

        ReplayPlanner.Decide(Letters.Valid() with { Timestamp = Letters.Noon.AddSeconds(-1) }, filter).Reason.Should().Be(SkipReason.OutsideFilter);
        ReplayPlanner.Decide(Letters.Valid() with { Timestamp = Letters.Noon }, filter).Replay.Should().BeTrue();
        ReplayPlanner.Decide(Letters.Valid() with { Timestamp = Letters.Noon.AddHours(1) }, filter).Replay.Should().BeTrue();
        ReplayPlanner.Decide(Letters.Valid() with { Timestamp = Letters.Noon.AddHours(2) }, filter).Reason.Should().Be(SkipReason.OutsideFilter);
    }

    [Fact]
    public void Un_mensaje_sin_clave_no_se_repite_porque_se_perderia_el_orden_por_orden()
    {
        ReplayPlanner.Decide(Letters.Valid() with { Key = null }, Any).Reason.Should().Be(SkipReason.NoKey);
        ReplayPlanner.Decide(Letters.Valid() with { Key = [] }, Any).Reason.Should().Be(SkipReason.NoKey);
    }

    [Theory]
    [InlineData(null, SkipReason.NoBody)]
    [InlineData("", SkipReason.NoBody)]
    [InlineData("{esto no es json", SkipReason.UnreadableBody)]
    [InlineData("[1,2]", SkipReason.UnreadableBody)]
    [InlineData("{\"version\":1}", SkipReason.InvalidOrder)]
    [InlineData("{\"orderId\":\"ORD-1\"}", SkipReason.InvalidOrder)]
    [InlineData("{\"orderId\":\"ORD-1\",\"version\":0}", SkipReason.InvalidOrder)]
    [InlineData("{\"orderId\":7,\"version\":1}", SkipReason.InvalidOrder)]
    [InlineData("{\"job\":{\"id\":\"ORD-1\"},\"sentOrder\":{\"id\":\"ORD-1\"}}", SkipReason.InvalidOrder)]
    [InlineData("{\"job\":{\"id\":\"ORD-1\"},\"sentRequest\":{\"version\":1}}", SkipReason.InvalidOrder)]
    public void Un_cuerpo_ilegible_o_sin_orden_valida_es_veneno_y_se_omite(string? body, SkipReason expected)
    {
        var letter = Letters.Valid("ORD-1") with { Value = body is null ? null : Letters.Bytes(body) };

        ReplayPlanner.Decide(letter, Any).Reason.Should().Be(expected);
    }

    [Fact]
    public void Si_el_expediente_del_cuerpo_no_es_la_clave_se_omite_para_no_romper_el_orden()
    {
        var letter = Letters.Valid("ORD-1") with { Key = Letters.Bytes("ORD-OTRA") };

        ReplayPlanner.Decide(letter, Any).Reason.Should().Be(SkipReason.KeyMismatch);
    }

    [Fact]
    public void Sin_cabecera_de_topic_de_origen_se_omite()
    {
        ReplayPlanner.Decide(Letters.Valid().WithoutHeader(ReplayPlanner.SourceTopicHeader), Any).Reason.Should().Be(SkipReason.NoSourceTopic);
    }

    [Fact]
    public void Un_topic_de_origen_que_no_es_el_del_expediente_de_SIL_se_omite()
    {
        var letter = Letters.Valid().WithoutHeader(ReplayPlanner.SourceTopicHeader);
        letter = letter with { Headers = [.. letter.Headers, new MessageHeader(ReplayPlanner.SourceTopicHeader, Letters.Bytes("otro.topic"))] };

        ReplayPlanner.Decide(letter, Any).Reason.Should().Be(SkipReason.UnexpectedSourceTopic);
    }

    [Fact]
    public void Cada_motivo_tiene_un_nombre_estable_y_uno_desconocido_falla()
    {
        Enum.GetValues<SkipReason>().Select(r => r.Wire()).Should().OnlyHaveUniqueItems().And.OnlyContain(n => n.Length > 0 && !n.Contains(' '));
        ((Action)(() => ((SkipReason)99).Wire())).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Un_filtro_vacio_no_tiene_criterios_y_cualquier_criterio_lo_cambia()
    {
        Any.HasCriteria.Should().BeFalse();
        Set(orders: ["A"]).HasCriteria.Should().BeTrue();
        Set(erp: ["A"]).HasCriteria.Should().BeTrue();
        new ReplayFilter { FromOffset = 0 }.HasCriteria.Should().BeTrue();
        new ReplayFilter { ToOffset = 0 }.HasCriteria.Should().BeTrue();
        new ReplayFilter { From = Letters.Noon }.HasCriteria.Should().BeTrue();
        new ReplayFilter { To = Letters.Noon }.HasCriteria.Should().BeTrue();
        new ReplayFilter { FromOffset = 2, ToOffset = 9 }.Range.Should().Be(new OffsetRange(2, 9));
    }
}
