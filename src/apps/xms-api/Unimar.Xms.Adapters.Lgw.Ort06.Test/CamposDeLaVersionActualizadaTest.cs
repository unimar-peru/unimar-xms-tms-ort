using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// Los campos de la v0.2 de ORT-06 con los nombres del Swagger de LOGAWARE: transportista, temperatura, presupuesto como lista con
/// indicadores de texto, <c>dctoRef</c> de la carga, y lo que no se envía (<c>paquetes[]</c> y lo «No soportado»).
/// </summary>
public sealed class CamposDeLaVersionActualizadaTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private static async Task<JsonObject> HeaderAsync(JsonObject? data = null, Ort06Options? options = null)
    {
        var catalog = Samples.Catalog();
        var effective = options ?? Samples.Options();
        var homologated = await Samples.Homologator(catalog, effective).HomologateAsync(Samples.Request(data ?? Samples.Data()), Cancel);
        homologated.IsSuccess.Should().BeTrue(homologated.IsFailure ? homologated.Error.Message : string.Empty);
        var call = Ort06Translator.Default.Translate(homologated.Value);
        return JsonNode.Parse(call.Value.Body)!.AsObject();
    }

    private static IEnumerable<string> Names(JsonNode? node) => node switch
    {
        JsonObject obj => obj.SelectMany(pair => new[] { pair.Key }.Concat(Names(pair.Value))),
        JsonArray array => array.SelectMany(Names),
        _ => [],
    };

    [Fact]
    public async Task El_transportista_viaja_con_su_documento_mapeado_cuando_SIL_lo_informa_y_se_omite_si_no()
    {
        (await HeaderAsync())["transportistaDctoIdentidadNumero"]!.GetValue<string>().Should().Be("20512345671");

        (await HeaderAsync(Samples.Mutate(d => d.Remove("transportista")))).ContainsKey("transportistaDctoIdentidadNumero").Should().BeFalse();
    }

    [Fact]
    public void Un_codigo_de_transportista_de_mas_de_64_caracteres_se_rechaza_con_su_campo()
    {
        var result = new Ort06Validator(Samples.Options()).ValidateModel(Samples.Request(Samples.Mutate(d => d["transportista"]!["codigo"] = new string('9', 65))));

        result.Error.Code.Should().Be("ort06.field.length");
        result.Error.Field.Should().Be("transportista.codigo");
    }

    [Fact]
    public async Task La_temperatura_viaja_como_numero_solo_con_carga_refrigerada()
    {
        var header = await HeaderAsync(options: Samples.Options(o => o.AdditionalData = AdditionalDataKeys.All));

        header["temperatura"]!.GetValue<decimal>().Should().Be(-0.5m);
        header["datosAdicionales"]!["dato10"]!.GetValue<string>().Should().Be("-0.5", "el texto sigue yendo a «Datos adicionales»");
    }

    [Fact]
    public async Task Sin_refrigeracion_o_sin_temperatura_no_hay_temperatura()
    {
        (await HeaderAsync(Samples.Mutate(d => d["refrigerada"] = false))).ContainsKey("temperatura").Should().BeFalse("solo cuando aplica");
        (await HeaderAsync(Samples.Mutate(d => d["reefer"]!.AsObject().Remove("temperatura")))).ContainsKey("temperatura").Should().BeFalse();
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-0.555")]
    [InlineData("1000000")]
    [InlineData("")]
    public void Una_temperatura_que_no_es_numero_con_carga_refrigerada_se_rechaza_y_sin_refrigeracion_no_importa(string text)
    {
        var validator = new Ort06Validator(Samples.Options());

        var refrigerated = validator.ValidateModel(Samples.Request(Samples.Mutate(d => d["reefer"]!["temperatura"] = text)));
        var dry = validator.ValidateModel(Samples.Request(Samples.Mutate(d => { d["refrigerada"] = false; d["reefer"]!["temperatura"] = text; })));

        refrigerated.Error.Code.Should().Be("ort06.reefer.temperature.invalid");
        refrigerated.Error.Field.Should().Be("reefer.temperatura");
        dry.IsSuccess.Should().BeTrue("la temperatura solo se valida cuando aplica");
    }

    [Fact]
    public async Task El_presupuesto_no_viaja_si_el_seguimiento_no_indica_ningun_valor()
    {
        var header = await HeaderAsync();

        header.ContainsKey("presupuesto").Should().BeFalse("ninguna fila del seguimiento de UNILOG fija un valor a enviar");
        Names(header).Should().NotContain(["presupuestoMonedaAbreviatura", "presupuestoNotas", "ordenVentaCreacionAutomatica"]);
    }

    [Fact]
    public async Task El_presupuesto_configurado_viaja_como_lista_con_solo_lo_configurado()
    {
        var options = Samples.Options(o =>
        {
            o.Budget = new Ort06Budget { CurrencyCode = "PEN", SalesOrderAutoCreate = "S", SalesOrderAutoApprove = "N" };
        });

        var header = await HeaderAsync(options: options);

        header["presupuesto"]!.ToJsonString().Should().Be("""[{"presupuestoMonedaAbreviatura":"PEN","ordenVentaCreacionAutomatica":"S","ordenVentaAprobacionAutomatica":"N"}]""",
            "C-09: en el Swagger presupuesto es una lista y los indicadores son texto (sus valores son pregunta abierta a LOGAWARE)");
        OrtContract.Check(JsonDocument.Parse(header.ToJsonString()).RootElement).Should().BeEmpty();
    }

    [Fact]
    public void Los_nombres_del_presupuesto_existen_en_el_esquema_del_Swagger()
    {
        const string schema = "TransportOrderTransportOperation.TransportOrderBudgetCriteriaModel";
        var ours = typeof(Ort06Budget).GetProperties().Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name).Where(n => n is not null).ToList();

        OrtContract.PropertiesOf(schema).Should().Contain(ours);
        ours.Should().Contain(OrtContract.RequiredOf(schema), "presupuestoMonedaAbreviatura es obligatoria");
        typeof(Ort06Budget).GetProperties().Where(p => p.Name.Contains("Auto", StringComparison.Ordinal)).Should().OnlyContain(p => p.PropertyType == typeof(string));
    }

    [Fact]
    public async Task Paquetes_se_omite_hasta_que_SIL_capture_contenedores_individuales()
    {
        var names = Names(await HeaderAsync()).ToList();

        names.Should().NotContain("paquetes", "G-024: no se envía hasta que SIL capture contenedores individuales");
        names.Should().NotContain(["etiqueta", "tipoUnidad", "sigla", "serie", "precintoA", "precintoB", "fragil", "alto"]);
    }

    [Fact]
    public async Task Lo_no_soportado_sin_valor_por_defecto_en_el_seguimiento_no_se_envia()
    {
        var header = await HeaderAsync();
        var names = Names(header).ToList();

        names.Should().NotContain(["localRecojoCodigo", "localEntregaCodigo", "contratoClienteGUID", "encargadoNroIdentificacion", "clasificacionVehicular"]);
        header["localRecojos"]!.AsArray().Should().OnlyContain(p => !p!.AsObject().ContainsKey("contactoNombre") && !p.AsObject().ContainsKey("contactoMail"), "F-061 a F-063: contactos por lugar «No soportado»");
        header["lugarEntregas"]!.AsArray().Should().OnlyContain(p => !p!.AsObject().ContainsKey("contactoNombre") && !p.AsObject().ContainsKey("contactoCelular"));
    }

    [Fact]
    public async Task Las_coordenadas_viajan_con_el_valor_por_defecto_del_seguimiento()
    {
        var header = await HeaderAsync();

        header["localRecojos"]!.AsArray().Should().OnlyContain(p => p!["localRecojoLatitud"]!.GetValue<string>() == "0.0" && p["localRecojoLongitud"]!.GetValue<string>() == "0.0");
        header["lugarEntregas"]!.AsArray().Should().OnlyContain(p => p!["localEntregaLatitud"]!.GetValue<string>() == "0.0" && p["localEntregaLongitud"]!.GetValue<string>() == "0.0");
    }

    [Fact]
    public async Task El_dctoRef_de_la_carga_lleva_el_booking_y_se_omite_si_no_cabe_en_20_caracteres()
    {
        var fits = (await HeaderAsync())["cargas"]!.AsArray();
        var tooLong = (await HeaderAsync(Samples.Mutate(d => d["booking"] = "bkg " + new string('9', 30))))["cargas"]!.AsArray();

        fits.Should().OnlyContain(c => c!["dctoRef"]!.GetValue<string>() == "BKG 123456");
        tooLong.Should().OnlyContain(c => !c!.AsObject().ContainsKey("dctoRef"));
    }

    [Fact]
    public async Task Todo_campo_que_se_envia_con_todo_lo_nuevo_existe_en_el_esquema_del_Swagger()
    {
        var options = Samples.Options(o => o.Budget = new Ort06Budget { CurrencyCode = "USD", Notes = "n" });

        var sent = await HeaderAsync(options: options);

        OrtContract.Check(JsonDocument.Parse(sent.ToJsonString()).RootElement).Should().BeEmpty("el esquema rechaza todo nombre que no conste en el Swagger");
    }

    [Fact]
    public void El_presupuesto_mal_configurado_impide_arrancar()
    {
        Samples.Options(o => o.Budget = new Ort06Budget { CurrencyCode = "PE" }).Problems().Should().Contain(p => p.StartsWith("Budget:CurrencyCode", StringComparison.Ordinal));
        Samples.Options(o => o.Budget = new Ort06Budget { Notes = new string('n', 501) }).Problems().Should().Contain(p => p.StartsWith("Budget:Notes", StringComparison.Ordinal));
        Samples.Options(o => o.Budget = null!).Problems().Should().Contain(p => p.StartsWith("Budget no puede", StringComparison.Ordinal));
        Samples.Options(o => o.Budget = new Ort06Budget { SalesOrderAutoCreate = "S" }).Problems()
            .Should().Contain(p => p.StartsWith("Budget:CurrencyCode es obligatoria", StringComparison.Ordinal), "presupuestoMonedaAbreviatura es obligatoria en el Swagger");
        Samples.Options().Problems().Should().NotContain(p => p.StartsWith("Budget", StringComparison.Ordinal));
    }
}
