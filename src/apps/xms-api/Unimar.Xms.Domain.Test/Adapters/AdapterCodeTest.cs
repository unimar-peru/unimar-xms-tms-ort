using FluentAssertions;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Domain.Test.Adapters;

public sealed class AdapterCodeTest
{
    [Theory]
    [InlineData("LGW-ORT-06", "LGW", "ORT")]
    [InlineData("ECO-TST-00", "ECO", "TST")]
    [InlineData("LGW-LO-01", "LGW", "LO")]
    [InlineData("LGW-CLI-01", "LGW", "CLI")]
    [InlineData("ABCDE-VWXYZ-99", "ABCDE", "VWXYZ")]
    public void Un_codigo_valido_expone_sistema_familia_y_numero(string text, string system, string family)
    {
        var result = AdapterCode.Create(text);

        result.IsSuccess.Should().BeTrue();
        result.Value.System.Should().Be(system);
        result.Value.Family.Should().Be(family);
        result.Value.Number.Should().Be(text[^2..]);
        result.Value.ToString().Should().Be(text);
    }

    [Fact]
    public void El_slug_es_el_codigo_en_minusculas_para_grupos_y_DLQ()
    {
        AdapterCode.Parse("LGW-ORT-06").Slug.Should().Be("lgw-ort-06");
    }

    [Fact]
    public void Los_niveles_de_grupo_son_el_sistema_y_la_familia()
    {
        var code = AdapterCode.Parse("LGW-ORT-06");

        code.SystemGroup.Should().Be("LGW");
        code.FamilyGroup.Should().Be("LGW-ORT");
    }

    [Theory]
    [InlineData(null, "adapter_code.empty")]
    [InlineData("", "adapter_code.empty")]
    [InlineData(" ", "adapter_code.format")]
    [InlineData("LGW", "adapter_code.format")]
    [InlineData("LGW-ORT", "adapter_code.format")]
    [InlineData("LGW-ORT-06-X", "adapter_code.format")]
    [InlineData("LGW--06", "adapter_code.family_invalid")]
    [InlineData("lgw-ORT-06", "adapter_code.system_invalid")]
    [InlineData("L-ORT-06", "adapter_code.system_invalid")]
    [InlineData("LGWXYZ-ORT-06", "adapter_code.system_invalid")]
    [InlineData("LG1-ORT-06", "adapter_code.system_invalid")]
    [InlineData("ÁGW-ORT-06", "adapter_code.system_invalid")]
    [InlineData("LGW-ort-06", "adapter_code.family_invalid")]
    [InlineData("LGW-O-06", "adapter_code.family_invalid")]
    [InlineData("LGW-ORT -06", "adapter_code.family_invalid")]
    [InlineData("LGW-ORT-6", "adapter_code.number_invalid")]
    [InlineData("LGW-ORT-006", "adapter_code.number_invalid")]
    [InlineData("LGW-ORT-0A", "adapter_code.number_invalid")]
    [InlineData("LGW-ORT-06 ", "adapter_code.number_invalid")]
    [InlineData("LGW-ORT-٠٦", "adapter_code.number_invalid")]
    public void Una_entrada_invalida_devuelve_su_error_sin_lanzar(string? text, string errorCode)
    {
        var result = AdapterCode.Create(text);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(errorCode);
    }

    [Fact]
    public void La_igualdad_es_por_valor()
    {
        var first = AdapterCode.Parse("LGW-ORT-06");
        var second = AdapterCode.Parse("LGW-ORT-06");
        var other = AdapterCode.Parse("LGW-ORT-07");

        first.Should().Be(second);
        (first == second).Should().BeTrue();
        first.GetHashCode().Should().Be(second.GetHashCode());
        first.Should().NotBe(other);
    }

    [Fact]
    public void Parse_lanza_con_el_codigo_de_error_si_la_entrada_es_invalida()
    {
        var parse = () => AdapterCode.Parse("lgw");

        parse.Should().Throw<FormatException>().WithMessage("adapter_code.format*");
    }
}
