using FluentAssertions;

namespace Unimar.Xms.Migrator.Test;

public sealed class MigratorTest
{
    private static (int Code, string Output, string Error) Run(string[] args, Func<string, string?>? environment = null)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var code = MigratorApp.RunAsync(args, new MigratorIo(environment ?? (_ => null), output, error), CancellationToken.None).GetAwaiter().GetResult();
        return (code, output.ToString(), error.ToString());
    }

    [Theory]
    [InlineData("", "Migrate")]
    [InlineData("migrate", "Migrate")]
    [InlineData("STATUS", "Status")]
    [InlineData("seed", "Seed")]
    [InlineData("--help", "Help")]
    [InlineData("-h", "Help")]
    public void Los_subcomandos_se_reconocen(string arg, string expected)
    {
        string[] args = arg.Length == 0 ? [] : [arg];

        CommandLine.Parse(args).Command.ToString().Should().Be(expected);
    }

    [Theory]
    [InlineData("migrate", "status")]
    public void Mas_de_un_subcomando_es_un_error_de_uso(string first, string second)
    {
        CommandLine.Parse([first, second]).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Un_subcomando_desconocido_no_se_repite_entero()
    {
        var result = CommandLine.Parse([new string('x', 60)]);

        result.IsValid.Should().BeFalse();
        result.Error.Should().Contain("…").And.NotContain(new string('x', 60));
    }

    [Theory]
    [InlineData("--connection=Server=x")]
    [InlineData("Server=db;Password=secreto")]
    public void La_cadena_de_conexion_no_se_acepta_por_argumento(string arg)
    {
        var result = CommandLine.Parse([arg]);

        result.Error.Should().Contain("no se acepta por argumento").And.NotContain("secreto");
    }

    [Fact]
    public void La_ayuda_sale_con_cero_y_documenta_los_codigos_de_salida()
    {
        var (code, output, _) = Run(["--help"]);

        code.Should().Be(ExitCodes.Ok);
        output.Should().Contain("ConnectionStrings__Xms").And.Contain("Códigos de salida");
    }

    [Fact]
    public async Task La_homologacion_oficial_viaja_en_el_ejecutable_y_no_lleva_producto_cliente_ni_direcciones()
    {
        var script = await OfficialHomologation.ReadAsync(TestContext.Current.CancellationToken);
        var statements = string.Join('\n', script.Split('\n').Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal)));

        foreach (var code in new[] { "'CONTAINER'", "'CONTENEDOR'", "'CNT'", "'EXPO'", "'CALLAO'", "'PAITA'", "'PIURA'" })
        {
            statements.Should().Contain(code);
        }

        statements.Should().NotContain("CargoType", "el producto viaja como en SIL").And.NotContain("CargoCategory").And.NotContain("Sil_Logaware_Clientes").And.NotContain("[Locations]");
        script.Should().NotContainAny("{", "}");
        script.Should().ContainAll(OfficialHomologation.Terminals, "la sección de terminales está lista para sus datos");
    }

    [Fact]
    public void La_carga_oficial_tambien_exige_la_conexion_por_entorno()
    {
        Run(["seed"]).Code.Should().Be(ExitCodes.Connection);
    }

    [Fact]
    public void Un_argumento_invalido_sale_con_uso_incorrecto()
    {
        var (code, _, error) = Run(["borrar-todo"]);

        code.Should().Be(ExitCodes.Usage);
        error.Should().Contain("Subcomando desconocido");
    }

    [Fact]
    public void Sin_variable_de_conexion_sale_con_sin_conexion()
    {
        var (code, _, error) = Run(["migrate"]);

        code.Should().Be(ExitCodes.Connection);
        error.Should().Contain("ConnectionStrings__Xms").And.Contain("XMS_MIGRATIONS_CONNECTION");
    }

    [Fact]
    public void Una_cadena_con_formato_invalido_sale_con_sin_conexion_sin_mostrarla()
    {
        var (code, _, error) = Run(["migrate"], _ => "esto no es una cadena=;;;Password");

        code.Should().Be(ExitCodes.Connection);
        error.Should().NotContain("esto no es una cadena");
    }

    [Fact]
    public void La_variable_primaria_gana_a_la_de_respaldo()
    {
        ConnectionSettings.Resolve(name => name == ConnectionSettings.PrimaryVariable ? "a" : "b").Should().Be("a");
        ConnectionSettings.Resolve(name => name == ConnectionSettings.FallbackVariable ? "b" : null).Should().Be("b");
        ConnectionSettings.Resolve(_ => " ").Should().BeNull();
    }

    [Fact]
    public void La_contrasena_y_la_cadena_se_borran_de_los_mensajes()
    {
        const string connection = "Server=db;User Id=sa;Password=Sup3rSecreto";

        var text = ConnectionSettings.Redact($"fallo con {connection} y Sup3rSecreto", connection);

        text.Should().NotContain("Sup3rSecreto").And.Contain("***");
    }
}
