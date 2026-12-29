using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Presentation.Configuration;

namespace Unimar.Xms.Presentation.IntegrationTest.Configuracion;

/// <summary>
/// D-012: la configuración de un adaptador llega en JSON (por defecto) o en YAML (opcional), con el mismo modelo
/// <c>Xms:Adapters:&lt;CÓDIGO&gt;:*</c>, y un adaptador usa un solo formato.
/// </summary>
public sealed class ConfiguracionDeAdaptadorTest : IDisposable
{
    private const string Json = """
        { "Xms": { "Adapters": { "ECO-TST-00": { "Enabled": true, "CallTimeout": "00:00:07", "CircuitBreaker": { "FailureRatio": 0.25, "MinimumThroughput": 9 } } } } }
        """;

    private const string Yaml = """
        Xms:
          Adapters:
            ECO-TST-00:
              Enabled: true
              CallTimeout: "00:00:07"
              CircuitBreaker:
                FailureRatio: 0.25
                MinimumThroughput: 9
        """;

    private readonly string _directory = Directory.CreateTempSubdirectory("xms-adapters-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private XmsOptions Load()
    {
        var configuration = new ConfigurationBuilder().AddXmsAdapterFiles(_directory).Build();
        return configuration.GetSection(XmsOptions.SectionName).Get<XmsOptions>()!;
    }

    private void Write(string name, string content) => File.WriteAllText(Path.Combine(_directory, name), content);

    private static void AssertSettings(XmsOptions options)
    {
        var settings = new AdapterSettingsCatalog(options).For(AdapterCatalog.EchoTest);
        settings.Enabled.Should().BeTrue();
        settings.CallTimeout.Should().Be(TimeSpan.FromSeconds(7));
        settings.CircuitBreaker.FailureRatio.Should().Be(0.25);
        settings.CircuitBreaker.MinimumThroughput.Should().Be(9);
    }

    [Fact]
    public void JSON_es_el_formato_por_defecto()
    {
        Write("ECO-TST-00.json", Json);

        AssertSettings(Load());
    }

    [Theory]
    [InlineData("ECO-TST-00.yaml")]
    [InlineData("ECO-TST-00.yml")]
    public void YAML_es_opcional_y_lleva_el_mismo_modelo_de_opciones(string file)
    {
        Write(file, Yaml);

        AssertSettings(Load());
    }

    /// <summary>Fija cómo se lee cada forma de YAML: el lector (YamlDotNet) va a una versión posterior a la que trae NetEscapades.</summary>
    [Fact]
    public void Cada_forma_de_YAML_se_lee_como_el_mismo_texto()
    {
        Write("ECO-TST-00.yaml", """
            # comentario
            Raiz:
              SinComillas: 046
              ConComillas: "046"
              Simples: 'it''s'
              Escape: "a\tb"
              Booleano: true
              Decimal: 0.25
              Tiempo: 1.00:00:00
              Url: https://tms.invalid/test-api
              Nulo: ~
              NuloEscrito: null
              Vacio: ""
              Acentos: Exportación «ñ»
              Bloque: |
                uno
                dos
              Plegado: >-
                uno
                dos
              Lista: [LCL, "LCL-LCL"]
              Bloques:
                - Nombre: primero
                - Nombre: segundo
              EnLinea: { A: 1, B: { C: dos } }
            """);

        var read = new ConfigurationBuilder().AddXmsAdapterFiles(_directory).Build().AsEnumerable()
            .Where(pair => pair.Value is not null).ToDictionary(pair => pair.Key, pair => pair.Value);

        read.Should().BeEquivalentTo(new Dictionary<string, string?>
        {
            ["Raiz:SinComillas"] = "046",
            ["Raiz:ConComillas"] = "046",
            ["Raiz:Simples"] = "it's",
            ["Raiz:Escape"] = "a\tb",
            ["Raiz:Booleano"] = "true",
            ["Raiz:Decimal"] = "0.25",
            ["Raiz:Tiempo"] = "1.00:00:00",
            ["Raiz:Url"] = "https://tms.invalid/test-api",
            ["Raiz:Vacio"] = "",
            ["Raiz:Acentos"] = "Exportación «ñ»",
            ["Raiz:Bloque"] = "uno\ndos\n",
            ["Raiz:Plegado"] = "uno dos",
            ["Raiz:Lista:0"] = "LCL",
            ["Raiz:Lista:1"] = "LCL-LCL",
            ["Raiz:Bloques:0:Nombre"] = "primero",
            ["Raiz:Bloques:1:Nombre"] = "segundo",
            ["Raiz:EnLinea:A"] = "1",
            ["Raiz:EnLinea:B:C"] = "dos",
        });
    }

    [Fact]
    public void Un_YAML_con_una_clave_repetida_o_mal_formado_hace_fallar_el_arranque()
    {
        Write("ECO-TST-00.yaml", "Raiz:\n  A: 1\n  A: 2\n");
        FluentActions.Invoking(Load).Should().Throw<Exception>();

        Write("ECO-TST-00.yaml", "Raiz: [sin cerrar");
        FluentActions.Invoking(Load).Should().Throw<Exception>();
    }

    [Fact]
    public void Un_adaptador_con_dos_formatos_hace_fallar_el_arranque()
    {
        Write("ECO-TST-00.json", Json);
        Write("ECO-TST-00.yaml", Yaml);

        FluentActions.Invoking(Load).Should().Throw<InvalidOperationException>().WithMessage("*un solo formato*ECO-TST-00*");
    }

    [Fact]
    public void Dos_adaptadores_pueden_usar_formatos_distintos()
    {
        Write("ECO-TST-00.json", Json);
        Write("LGW-ORT-06.yaml", Yaml.Replace("ECO-TST-00", "LGW-ORT-06", StringComparison.Ordinal));

        var options = Load();

        options.Adapters.Keys.Should().BeEquivalentTo("ECO-TST-00", "LGW-ORT-06");
    }

    [Fact]
    public void Un_archivo_que_no_se_llama_como_un_codigo_de_adaptador_hace_fallar_el_arranque()
    {
        Write("eco.json", Json);

        FluentActions.Invoking(Load).Should().Throw<InvalidOperationException>().WithMessage("*eco*código de adaptador*");
    }

    [Fact]
    public void Sin_directorio_no_hay_configuracion_de_adaptadores_y_no_falla()
    {
        var configuration = new ConfigurationBuilder().AddXmsAdapterFiles(Path.Combine(_directory, "no-existe")).Build();

        configuration.GetSection(XmsOptions.SectionName).Get<XmsOptions>().Should().BeNull();
    }

    [Fact]
    public void Otros_archivos_del_directorio_se_ignoran()
    {
        Write("LEEME.md", "no es configuración");
        Write("ECO-TST-00.json", Json);

        AssertSettings(Load());
    }

    [Fact]
    public void El_archivo_de_ECO_TST_00_que_viaja_con_el_host_es_valido_y_deja_al_adaptador_apagado_por_omision()
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "config", "adapters");
        var configuration = new ConfigurationBuilder().AddXmsAdapterFiles(shipped).Build();

        var settings = new AdapterSettingsCatalog(configuration.GetSection(XmsOptions.SectionName).Get<XmsOptions>()!).For(AdapterCatalog.EchoTest);

        settings.Enabled.Should().BeFalse("encenderlo es decisión del entorno, no del archivo");
        settings.CircuitBreaker.BreakDuration.Should().Be(TimeSpan.FromSeconds(15));
    }
}
