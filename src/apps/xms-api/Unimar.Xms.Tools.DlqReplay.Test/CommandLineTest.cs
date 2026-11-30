using FluentAssertions;

namespace Unimar.Xms.Tools.DlqReplay.Test;

public sealed class CommandLineTest
{
    private static CommandLineResult Parse(params string[] args) => CommandLine.Parse(args);

    [Fact]
    public void Sin_adaptador_es_un_error_de_uso()
    {
        Parse("--orden", "ORD-1").Error.Should().Contain("--adaptador");
        Parse().IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData("LGW-ORT")]
    [InlineData("lgw ort 06")]
    [InlineData("L-O-0")]
    [InlineData("LGW-ORT-6")]
    public void El_codigo_del_adaptador_se_valida_con_AdapterCode(string code)
    {
        Parse("--adaptador", code).Error.Should().Contain("no es un código válido");
    }

    [Fact]
    public void El_codigo_se_acepta_en_minusculas_y_por_omision_es_un_simulacro_con_tope_10()
    {
        var result = Parse("--adaptador", "lgw-ort-06");

        result.IsValid.Should().BeTrue();
        result.Options!.Adapter.ToString().Should().Be("LGW-ORT-06");
        result.Options.Execute.Should().BeFalse("--dry-run es el valor por omisión");
        result.Options.Limit.Should().Be(10);
        result.LogPath.Should().BeNull();
    }

    [Fact]
    public void Ejecutar_sin_ningun_filtro_se_rechaza_porque_la_herramienta_no_decide_que_repetir()
    {
        var result = Parse("--adaptador", "LGW-ORT-06", "--ejecutar");

        result.Error.Should().Contain("al menos un filtro");
    }

    [Fact]
    public void Ejecutar_con_filtros_los_lee_todos()
    {
        var result = Parse(
            "--adaptador", "LGW-ORT-06", "--ejecutar", "--orden", "ORD-1", "--orden", "ORD-2", "--erp-codigo", "ERP-1",
            "--desde-offset", "3", "--hasta-offset", "9", "--desde", "2026-11-18T10:00:00Z", "--hasta", "2026-11-18T11:00:00Z",
            "--tope", "25", "--registro", "salida.jsonl");

        result.IsValid.Should().BeTrue();
        var options = result.Options!;
        options.Execute.Should().BeTrue();
        options.Limit.Should().Be(25);
        options.Filter.Orders.Should().BeEquivalentTo("ORD-1", "ORD-2");
        options.Filter.ErpCodes.Should().BeEquivalentTo("ERP-1");
        options.Filter.FromOffset.Should().Be(3);
        options.Filter.ToOffset.Should().Be(9);
        options.Filter.From.Should().Be(new DateTimeOffset(2026, 11, 18, 10, 0, 0, TimeSpan.Zero));
        options.Filter.To.Should().Be(new DateTimeOffset(2026, 11, 18, 11, 0, 0, TimeSpan.Zero));
        result.LogPath.Should().Be("salida.jsonl");
    }

    [Fact]
    public void Ejecutar_y_dry_run_se_excluyen()
    {
        Parse("--adaptador", "LGW-ORT-06", "--ejecutar", "--dry-run", "--orden", "A").Error.Should().Contain("se excluyen");
        Parse("--adaptador", "LGW-ORT-06", "--dry-run").IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1001")]
    [InlineData("-1")]
    [InlineData("diez")]
    public void El_tope_debe_estar_entre_1_y_1000(string value)
    {
        Parse("--adaptador", "LGW-ORT-06", "--tope", value).Error.Should().Contain("--tope");
    }

    [Theory]
    [InlineData("--desde-offset", "x")]
    [InlineData("--hasta-offset", "-3")]
    [InlineData("--desde", "ayer")]
    [InlineData("--hasta", "mañana por la tarde")]
    public void Un_valor_mal_formado_es_un_error_de_uso(string option, string value)
    {
        Parse("--adaptador", "LGW-ORT-06", option, value).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Los_rangos_invertidos_se_rechazan()
    {
        Parse("--adaptador", "LGW-ORT-06", "--desde-offset", "9", "--hasta-offset", "3").Error.Should().Contain("--desde-offset");
        Parse("--adaptador", "LGW-ORT-06", "--desde", "2026-11-18T12:00:00Z", "--hasta", "2026-11-18T11:00:00Z").Error.Should().Contain("--desde");
    }

    [Fact]
    public void Un_argumento_desconocido_o_sin_valor_es_un_error_y_no_se_repite_entero()
    {
        Parse("--adaptador", "LGW-ORT-06", "--bootstrap-servers=algo-muy-largo-con-un-secreto-que-no-debe-salir").Error
            .Should().Contain("desconocido").And.NotContain("secreto-que-no-debe-salir");
        Parse("--adaptador").Error.Should().Contain("Falta el valor");
    }

    [Fact]
    public void La_ayuda_se_pide_con_ayuda_o_h()
    {
        Parse("--ayuda").ShowHelp.Should().BeTrue();
        Parse("-h").ShowHelp.Should().BeTrue();
        CommandLine.Usage.Should().Contain("--ejecutar").And.Contain("--dry-run").And.Contain("--tope");
    }
}
