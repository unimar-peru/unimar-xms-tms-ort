using FluentAssertions;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Domain.Test.Adapters;

public sealed class AdapterSelectorTest
{
    private static readonly AdapterCode Ort06 = AdapterCode.Parse("LGW-ORT-06");

    [Theory]
    [InlineData("LGW-ORT-06", true)]
    [InlineData("LGW-ORT", true)]
    [InlineData("LGW", true)]
    [InlineData("LGW-ORT-07", false)]
    [InlineData("LGW-LO", false)]
    [InlineData("ECO", false)]
    public void El_selector_casa_por_codigo_exacto_o_por_prefijo(string selector, bool expected)
    {
        var result = AdapterSelector.Create(selector);

        result.IsSuccess.Should().BeTrue();
        result.Value.Matches(Ort06).Should().Be(expected);
    }

    [Fact]
    public void Un_prefijo_no_casa_por_texto_parcial_sino_por_nivel()
    {
        var selector = AdapterSelector.Create("LG").Value;
        var other = AdapterCode.Parse("LGW-ORT-06");

        selector.Matches(other).Should().BeFalse();
    }

    [Theory]
    [InlineData("LGW", 1, false)]
    [InlineData("LGW-ORT", 2, false)]
    [InlineData("LGW-ORT-06", 3, true)]
    public void El_selector_dice_cuantos_niveles_fija(string text, int levels, bool exact)
    {
        var selector = AdapterSelector.Create(text).Value;

        selector.Levels.Should().Be(levels);
        selector.IsExact.Should().Be(exact);
        selector.ToString().Should().Be(text);
    }

    [Theory]
    [InlineData(null, "adapter_code.empty")]
    [InlineData("", "adapter_code.empty")]
    [InlineData("lgw", "adapter_selector.format")]
    [InlineData("LGW-ort", "adapter_selector.format")]
    [InlineData("LGW-ORT-6", "adapter_selector.format")]
    [InlineData("LGW-ORT-06-1", "adapter_selector.format")]
    [InlineData("LGW-06", "adapter_selector.format")]
    public void Un_selector_invalido_devuelve_su_error(string? text, string errorCode)
    {
        var result = AdapterSelector.Create(text);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(errorCode);
    }

    [Fact]
    public void ForCode_apunta_exactamente_al_codigo_y_es_igual_por_valor()
    {
        var byCode = AdapterSelector.ForCode(Ort06);
        var parsed = AdapterSelector.Create("LGW-ORT-06").Value;

        byCode.Should().Be(parsed);
        byCode.GetHashCode().Should().Be(parsed.GetHashCode());
        byCode.Matches(Ort06).Should().BeTrue();
        byCode.Equals(AdapterSelector.Create("LGW-ORT").Value).Should().BeFalse();
        byCode.Equals(null).Should().BeFalse();
    }
}
