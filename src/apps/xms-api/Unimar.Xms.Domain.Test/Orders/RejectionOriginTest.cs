using FluentAssertions;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Domain.Test.Orders;

public sealed class RejectionOriginTest
{
    [Theory]
    [InlineData(RejectionOrigin.XmsValidation, "xms-validation")]
    [InlineData(RejectionOrigin.XmsHomologation, "xms-homologation")]
    [InlineData(RejectionOrigin.Provider, "provider")]
    public void Cada_origen_tiene_su_nombre_estable_en_el_contrato(RejectionOrigin origin, string wire)
    {
        origin.Wire().Should().Be(wire);
    }

    [Fact]
    public void Los_origenes_son_un_conjunto_cerrado_de_tres()
    {
        Enum.GetValues<RejectionOrigin>().Should().HaveCount(3);
        FluentActions.Invoking(() => ((RejectionOrigin)99).Wire()).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Un_error_simple_se_aplana_a_si_mismo_y_uno_resumen_a_sus_hallazgos()
    {
        var single = new Error("a", "A", "campo");
        var summary = new Error("a", "A; B") { Findings = [single, new Error("b", "B")] };

        single.Flatten().Should().ContainSingle().Which.Should().Be(single);
        single.Field.Should().Be("campo");
        summary.Flatten().Select(e => e.Code).Should().Equal("a", "b");
        default(Error).Findings.Should().BeEmpty();
    }
}
