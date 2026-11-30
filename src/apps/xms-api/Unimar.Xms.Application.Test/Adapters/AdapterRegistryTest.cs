using FluentAssertions;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Test.Adapters;

public sealed class AdapterRegistryTest
{
    private static AdapterRegistration Row(string code) => new(
        AdapterCode.Parse(code), "api", AdapterDirection.Outbound, AdapterMode.ByEvent, AdapterStatus.InDesign, "PRD-XMS-001");

    private static AdapterRegistry Registry() =>
        new([Row("LGW-ORT-07"), Row("LGW-ORT-06"), Row("LGW-CLI-01"), Row("ECO-TST-00")]);

    [Fact]
    public void Require_devuelve_la_fila_de_un_codigo_registrado()
    {
        var result = Registry().Require(AdapterCode.Parse("LGW-ORT-06"));

        result.IsSuccess.Should().BeTrue();
        result.Value.Code.ToString().Should().Be("LGW-ORT-06");
    }

    [Fact]
    public void Require_rechaza_un_codigo_que_no_consta_en_el_registro()
    {
        var result = Registry().Require(AdapterCode.Parse("LGW-ORT-99"));

        result.IsFailure.Should().BeTrue();
        result.Error.Should().Be(AdapterRegistry.NotRegistered);
    }

    [Theory]
    [InlineData("LGW-ORT-06", "LGW-ORT-06")]
    [InlineData("LGW-ORT", "LGW-ORT-06,LGW-ORT-07")]
    [InlineData("LGW", "LGW-CLI-01,LGW-ORT-06,LGW-ORT-07")]
    [InlineData("ECO", "ECO-TST-00")]
    [InlineData("XYZ", "")]
    public void Find_filtra_por_codigo_exacto_o_por_prefijo(string selector, string expected)
    {
        var found = Registry().Find(AdapterSelector.Create(selector).Value);

        string.Join(',', found.Select(r => r.Code.ToString())).Should().Be(expected);
    }

    [Fact]
    public void All_lista_todos_ordenados_por_codigo()
    {
        Registry().All.Select(r => r.Code.ToString())
            .Should().Equal("ECO-TST-00", "LGW-CLI-01", "LGW-ORT-06", "LGW-ORT-07");
    }

    [Fact]
    public void Un_codigo_repetido_es_un_error_de_configuracion()
    {
        var build = () => new AdapterRegistry([Row("LGW-ORT-06"), Row("LGW-ORT-06")]);

        build.Should().Throw<ArgumentException>();
    }
}
