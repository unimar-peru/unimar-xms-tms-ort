using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// Traducir (RF-XMS-005 y 006, CA-XMS-008 a 010) y contrato: el cuerpo de ORT-06 es la orden plana del Swagger de LOGAWARE y se
/// prueba contra su esquema (nombres, obligatorios, largos, tipos y fechas: el contrato ejecutable del simulador, <see cref="OrtContract"/>).
/// </summary>
public sealed class TranslatorAndContractTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private static async Task<JsonObject> TranslatedAsync(JsonObject? data = null, string? erp = "SIM-ACC-001", Ort06Options? options = null)
    {
        var catalog = Samples.Catalog();
        var homologated = await Samples.Homologator(catalog, options ?? Samples.Options()).HomologateAsync(Samples.Request(data ?? Samples.Data(), erp: erp), Cancel);
        var call = Ort06Translator.Default.Translate(homologated.Value);
        call.IsSuccess.Should().BeTrue();
        call.Value.Operation.Should().Be("TransportOrder-06");
        return JsonNode.Parse(call.Value.Body)!.AsObject();
    }

    // La orden es el cuerpo entero: ORT-06 recibe un objeto plano, sin «cabecera».
    private static JsonObject Header(JsonObject body) => body;

    private static IEnumerable<string> PropertyNames(JsonNode? node) => node switch
    {
        JsonObject obj => obj.SelectMany(pair => new[] { pair.Key }.Concat(PropertyNames(pair.Value))),
        JsonArray array => array.SelectMany(PropertyNames),
        _ => [],
    };

    [Fact]
    public async Task El_alta_lleva_el_erpCodigo_de_la_solicitud_y_nunca_numero_de_contenedor_ni_precintos()
    {
        var header = Header(await TranslatedAsync());

        header["erpCodigo"]!.GetValue<string>().Should().Be("SIM-ACC-001");
        header["evento"].Should().BeNull("el alta y el reenvío se infieren por erpCodigo; solo «C» está documentado");
        var names = PropertyNames(header).ToList();
        names.Should().NotContain("sigla").And.NotContain("serie").And.NotContain("precintoA").And.NotContain("precintoB", "RN-ORT-03: el contenedor y los precintos vuelven por conciliación");
    }

    [Fact]
    public async Task El_booking_y_el_expediente_van_a_los_documentos_de_referencia_y_el_cliente_a_su_identidad()
    {
        var header = Header(await TranslatedAsync());

        header["dctoReferenciaA"]!.GetValue<string>().Should().Be("EXP-2026-0001", "F-004: A lleva el N.° de expediente (D-052)");
        header["dctoReferenciaB"]!.GetValue<string>().Should().Be("BKG 123456", "F-005: B lleva el N.° de booking (D-052)");
        header["clienteDctoIdentidadNumero"]!.GetValue<string>().Should().Be("20100412447");
        header["contactoCelular"]!.GetValue<string>().Should().Be("999123456");
    }

    [Fact]
    public async Task Los_catalogos_viajan_con_lo_homologado_y_el_producto_sin_equivalencia_con_lo_de_SIL()
    {
        var header = Header(await TranslatedAsync());

        header["tipoCargaCodigoERP"]!.GetValue<string>().Should().Be("PALTA-HASS", "el producto no tiene equivalencia: viaja el de SIL");
        header["tipoCargaNombre"]!.GetValue<string>().Should().Be("Palta Hass");
        header["categoriaCargaCodigoERP"]!.GetValue<string>().Should().Be("CAT-AGRO");
        header["tipoServicioNombre"]!.GetValue<string>().Should().Be("EXPO", "F-014: el código del tipo de operación");
        header["centroCostoCodigo"]!.GetValue<string>().Should().Be("CC-CALLAO");
        header["prioridadNombre"]!.GetValue<string>().Should().Be("MEDIA");
        header["ftlltl"]!.GetValue<string>().Should().Be("F", "F-008: full por omisión en la fase 1");
        header["aireAcondicionado"]!.GetValue<bool>().Should().BeTrue();
    }

    [Fact]
    public async Task La_plantilla_de_exportacion_FCL_arma_dos_recojos_dos_entregas_y_dos_tramos()
    {
        var header = Header(await TranslatedAsync());

        header["puntoaPunto"]!.GetValue<bool>().Should().BeFalse();
        header["entregaTotalUnViaje"]!.GetValue<bool>().Should().BeFalse("F-023: el seguimiento fija False");
        header["localRecojos"]!.AsArray().Select(r => r!["localRecojoNombre"]!.GetValue<string>()).Should().Equal("DEPOSITO TEMPORAL CALLAO", "PLANTA AGRO SUR");
        header["lugarEntregas"]!.AsArray().Select(r => r!["localEntregaNombre"]!.GetValue<string>()).Should().Equal("PLANTA AGRO SUR", "TERMINAL APM CALLAO");
        var plan = header["planes"]!.AsArray();
        plan.Should().HaveCount(2);
        plan[0]!["localRecojoNombre"]!.GetValue<string>().Should().Be("DEPOSITO TEMPORAL CALLAO");
        plan[0]!["localEntregaNombre"]!.GetValue<string>().Should().Be("PLANTA AGRO SUR");
        plan[1]!["localRecojoNombre"]!.GetValue<string>().Should().Be("PLANTA AGRO SUR");
        plan[1]!["localEntregaNombre"]!.GetValue<string>().Should().Be("TERMINAL APM CALLAO");
    }

    [Fact]
    public async Task La_cabecera_lleva_la_carga_vacia_del_tramo_1_y_la_llena_del_tramo_2_por_tipo_de_contenedor()
    {
        var header = Header(await TranslatedAsync());

        var cargo = header["cargas"]!.AsArray();
        cargo.Select(c => c!["nombre"]!.GetValue<string>()).Should().Equal(
            "Contenedor 40RH Vacio", "Contenedor 20GP Vacio", "Contenedor 40RH Lleno", "Contenedor 20GP Lleno");
        cargo.Should().OnlyContain(c => c!["dctoRef"]!.GetValue<string>() == "BKG 123456", "F-044: la carga lleva el N.° de booking");
        cargo.Should().OnlyContain(c => c!["undCantidadNombre"]!.GetValue<string>() == "CNT", "F-045");
        cargo[0]!["cantidad"]!.GetValue<int>().Should().Be(2);
        cargo[0]!["peso"]!.GetValue<decimal>().Should().Be(52000.5m);
        cargo[0]!["volumen"]!.GetValue<decimal>().Should().Be(134.6m);
        var plan = header["planes"]!.AsArray();
        plan[0]!["cargas"]!.AsArray().Select(c => c!["nombre"]!.GetValue<string>()).Should().Equal("Contenedor 40RH Vacio", "Contenedor 20GP Vacio");
        plan[1]!["cargas"]!.AsArray().Select(c => c!["nombre"]!.GetValue<string>()).Should().Equal("Contenedor 40RH Lleno", "Contenedor 20GP Lleno");
    }

    [Fact]
    public async Task Las_fechas_van_en_hora_de_Lima_sin_zona_con_el_formato_de_cada_campo()
    {
        var header = Header(await TranslatedAsync());

        header["fechaInicioReq"]!.GetValue<string>().Should().Be("2026-12-01T13:00:00", "F-024: fecha y hora de llenado; 18:00Z es 13:00 en Lima");
        header["fechaFinReq"]!.GetValue<string>().Should().Be("2026-12-02T10:00:00", "el fin de la última ventana (ingreso a puerto + 60 min)");
        var pickup = header["localRecojos"]![0]!;
        pickup["ventanaHorariaInicio"]!.GetValue<string>().Should().Be("2026-12-01T08:00");
        pickup["ventanaHorariaFin"]!.GetValue<string>().Should().Be("2026-12-01T09:00");
        var leg = header["planes"]![0]!;
        leg["localRecojoVentanaHorariaInicio"]!.GetValue<string>().Should().Be("2026-12-01T08:00");
        leg["localEntregaVentanaHorariaInicio"]!.GetValue<string>().Should().Be("2026-12-01T13:00:00", "las ventanas de entrega del plan llevan segundos (R-06)");
        leg["localEntregaVentanaHorariaFin"]!.GetValue<string>().Should().Be("2026-12-01T15:30:00");
    }

    [Fact]
    public async Task Por_omision_viajan_los_17_datos_adicionales_registrados_en_el_TMS()
    {
        Additional(await TranslatedAsync()).Should().Equal(new Dictionary<string, string>
        {
            ["dato01"] = "118", ["dato02"] = "40", ["dato03"] = "FX123A", ["dato04"] = "2026-12-04T00:00", ["dato05"] = "2026-12-02T17:00", ["dato06"] = "PECLL",
            ["dato07"] = "NLRTM", ["dato08"] = "MSC", ["dato09"] = "MSC ANNA", ["dato10"] = "-0.5", ["dato11"] = "15", ["dato12"] = "Sí", ["dato13"] = "No",
            ["dato14"] = "No", ["dato15"] = "Sí", ["dato16"] = "Sí", ["dato17"] = "Sí",
        });
    }

    private static Dictionary<string, string> Additional(JsonObject body) =>
        body["datosAdicionales"]!.AsObject().ToDictionary(pair => pair.Key, pair => pair.Value!.GetValue<string>());

    [Fact]
    public async Task La_configuracion_decide_que_datos_adicionales_viajan_y_se_puede_no_enviar_ninguno()
    {
        var one = await TranslatedAsync(options: Samples.Options(o => o.AdditionalData = ["dato01", "dato02", "dato09"]));
        var none = await TranslatedAsync(options: Samples.Options(o => o.AdditionalData = []));

        one["datosAdicionales"]!.ToJsonString().Should().Be("""{"dato01":"118","dato02":"40","dato09":"MSC ANNA"}""");
        none.ContainsKey("datosAdicionales").Should().BeFalse();
    }

    [Fact]
    public async Task Con_todos_activados_cada_dato_adicional_usa_su_posicion_con_valores_normalizados()
    {
        var extra = Header(await TranslatedAsync(options: Samples.Options(o => o.AdditionalData = AdditionalDataKeys.All)))["datosAdicionales"]!.AsObject();

        extra["dato01"]!.GetValue<string>().Should().Be("118");
        extra["dato02"]!.GetValue<string>().Should().Be("40");
        extra["dato03"]!.GetValue<string>().Should().Be("FX123A");
        extra["dato04"]!.GetValue<string>().Should().Be("2026-12-04T00:00", "ETD en hora de Lima");
        extra["dato05"]!.GetValue<string>().Should().Be("2026-12-02T17:00");
        extra["dato06"]!.GetValue<string>().Should().Be("PECLL");
        extra["dato07"]!.GetValue<string>().Should().Be("NLRTM");
        extra["dato08"]!.GetValue<string>().Should().Be("MSC");
        extra["dato09"]!.GetValue<string>().Should().Be("MSC ANNA");
        extra["dato10"]!.GetValue<string>().Should().Be("-0.5");
        extra["dato11"]!.GetValue<string>().Should().Be("15");
        extra["dato12"]!.GetValue<string>().Should().Be("Sí");
        extra["dato13"]!.GetValue<string>().Should().Be("No");
        extra["dato15"]!.GetValue<string>().Should().Be("Sí");
        extra["dato16"]!.GetValue<string>().Should().Be("Sí");
        extra["dato17"]!.GetValue<string>().Should().Be("Sí", "un peso se estimó");
        extra["dato18"]!.GetValue<string>().Should().Be("CD-77");
        extra["dato19"]!.GetValue<string>().Should().Be("CP-88");
        OrtContract.PropertiesOf("TransportOrderTransportOperation.TransportOrderAdditionalDataCriteriaModel").Should().Contain(AdditionalDataKeys.All);
    }

    [Fact]
    public async Task Un_dato_configurado_que_la_orden_no_trae_viaja_vacio_y_el_peso_declarado_dice_No()
    {
        var data = Samples.Mutate(d =>
        {
            d.Remove("maritimo");
            d.Remove("reefer");
            d["citas"]!.AsObject().Remove("cutOff");
            d["refrigerada"] = false;
            d["contenedores"]![1]!["pesoKg"] = 100;
        });

        var header = Header(await TranslatedAsync(data));

        var extra = Additional(header);
        extra.Should().NotContainKey("dato01", "la aduana no se manda vacía: sin ella, la validación previa ya rechazó la orden");
        extra["dato02"].Should().Be("40");
        extra.Where(pair => string.CompareOrdinal(pair.Key, "dato03") >= 0 && pair.Key != "dato17").Should().HaveCount(14).And.OnlyContain(pair => pair.Value.Length == 0);
        extra["dato17"].Should().Be("No", "todo el peso es declarado");
        extra.Should().NotContainKeys("dato18", "dato19");
        header["aireAcondicionado"].Should().BeNull();
        OrtContract.Check(JsonDocument.Parse(header.ToJsonString()).RootElement).Should().BeEmpty("el esquema admite textos vacíos");
    }

    [Fact]
    public async Task Reenviar_la_misma_orden_produce_exactamente_el_mismo_cuerpo_con_la_misma_clave()
    {
        var first = await TranslatedAsync();
        var second = await TranslatedAsync();

        second.ToJsonString().Should().Be(first.ToJsonString());
        Header(second)["erpCodigo"]!.GetValue<string>().Should().Be("SIM-ACC-001");
    }

    [Fact]
    public async Task Un_cambio_en_SIL_viaja_completo_con_la_misma_clave()
    {
        var changed = Samples.Mutate(d => d["contenedores"]![0]!["cantidad"] = 5);

        var header = Header(await TranslatedAsync(changed));

        header["erpCodigo"]!.GetValue<string>().Should().Be("SIM-ACC-001");
        header["cargas"]![0]!["cantidad"]!.GetValue<int>().Should().Be(5);
        header["localRecojos"]!.AsArray().Should().HaveCount(2, "el reenvío es completo, no un parche");
    }

    [Fact]
    public async Task La_anulacion_C_es_la_orden_entera_del_alta_con_el_evento_y_el_motivo_delante_de_las_notas()
    {
        var upsert = await TranslatedAsync(Samples.Data());
        var data = Samples.Mutate(d => d["motivoAnulacion"] = " Cliente cancela ");
        var cancel = await Samples.Homologator(Samples.Catalog()).HomologateAsync(Samples.Request(data, OrderAction.Cancel), Cancel);

        var header = Header(JsonNode.Parse(Ort06Translator.Default.Translate(cancel.Value).Value.Body)!.AsObject());

        header["evento"]!.GetValue<string>().Should().Be("C");
        header["notas"]!.GetValue<string>().Should().Be("Cliente cancela · Carga delicada");
        OrtContract.Check(JsonDocument.Parse(header.ToJsonString()).RootElement, cancelRequiresFullOrder: true).Should().BeEmpty("cumple lo que ORT-06 exige para anular");
        header.Remove("evento");
        header["notas"] = upsert["notas"]!.DeepClone();
        JsonNode.DeepEquals(header, upsert).Should().BeTrue("lo demás es exactamente lo que llevó el alta");
    }

    [Theory]
    [InlineData(null, "Carga delicada", "Carga delicada")]
    [InlineData("Cliente cancela", null, "Cliente cancela")]
    [InlineData(null, null, null)]
    public async Task Las_notas_de_la_anulacion_llevan_lo_que_haya_de_motivo_y_notas(string? reason, string? notes, string? expected)
    {
        (await CancelNotesAsync(reason, notes)).Should().Be(expected);
    }

    [Fact]
    public async Task Si_el_motivo_y_las_notas_no_caben_juntos_viaja_solo_el_motivo()
    {
        var notes = new string('n', 400);

        (await CancelNotesAsync(new string('m', 97), notes)).Should().HaveLength(500);
        (await CancelNotesAsync(new string('m', 98), notes)).Should().Be(new string('m', 98));
    }

    private static async Task<string?> CancelNotesAsync(string? reason, string? notes)
    {
        var data = Samples.Mutate(d => (d["motivoAnulacion"], d["notas"]) = (reason, notes));
        var cancel = await Samples.Homologator(Samples.Catalog()).HomologateAsync(Samples.Request(data, OrderAction.Cancel), Cancel);
        return JsonNode.Parse(Ort06Translator.Default.Translate(cancel.Value).Value.Body)!["notas"]?.GetValue<string>();
    }

    [Fact]
    public void Una_anulacion_sin_datos_legibles_o_una_orden_no_homologada_no_se_traducen()
    {
        Ort06Translator.Default.Translate(Samples.Request(data: null, action: OrderAction.Cancel)).Error.Code.Should().Be("ort06.homologated.unreadable");
        Ort06Translator.Default.Translate(Samples.Request(Samples.CancelData(), OrderAction.Cancel)).Error.Code.Should()
            .Be("ort06.homologated.unreadable", "una anulación sin homologar no lleva el documento de LOGAWARE y no se manda el RUC de SIL");
        Ort06Translator.Default.Translate(Samples.Request(Samples.Data())).Error.Code.Should().Be("ort06.homologated.unreadable");
        Ort06Translator.Default.Translate(Samples.Request(data: null)).Error.Code.Should().Be("ort06.homologated.unreadable");
        FluentActions.Invoking(() => Ort06Translator.Default.Translate(null!)).Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public async Task El_cuerpo_de_ORT_06_es_un_objeto_plano_sin_cabecera()
    {
        var body = await TranslatedAsync();

        body.ContainsKey("cabecera").Should().BeFalse("C-07: el Swagger recibe la orden plana");
        body["erpCodigo"]!.GetValue<string>().Should().Be("SIM-ACC-001");
        body.Select(p => p.Key).Should().Contain(["cargas", "localRecojos", "lugarEntregas", "planes"]).And.NotContain(["carga", "recojo", "entrega", "plan"]);
        body["localRecojos"]!.AsArray().Should().OnlyContain(p => p!.AsObject().ContainsKey("localRecojoLongitud") && !p.AsObject().ContainsKey("ortRECLocalLongitud"));
    }

    [Fact]
    public async Task Todo_campo_enviado_existe_en_el_esquema_del_Swagger_y_estan_sus_obligatorios()
    {
        var body = await TranslatedAsync();

        OrtContract.Check(JsonDocument.Parse(body.ToJsonString()).RootElement, cancelRequiresFullOrder: true)
            .Should().BeEmpty("el adaptador no inventa nombres ni deja fuera obligatorios: el esquema rechaza propiedades desconocidas");
        body.Select(p => p.Key).Should().Contain(OrtContract.RequiredOf(OrtContract.RequestSchema), "los 11 obligatorios de la cabecera del Swagger");
    }

    [Fact]
    public async Task El_cuerpo_traducido_cumple_los_obligatorios_largos_y_formatos_de_ORT_06()
    {
        var header = Header(await TranslatedAsync());

        OrtContract.Check(JsonDocument.Parse(header.ToJsonString()).RootElement).Should().BeEmpty();
    }

    [Fact]
    public async Task Los_campos_opcionales_sin_dato_se_omiten_y_no_viajan_como_nulos()
    {
        var json = (await TranslatedAsync()).ToJsonString();

        json.Should().NotContain("null");
        json.Should().NotContain("contratoClienteGUID").And.NotContain("presupuestoVenta").And.NotContain("presupuestoCompra")
            .And.NotContain("clasificacionActivo").And.NotContain("encargadoNroIdentificacion", "«No soportado» sin valor por defecto no se envía");
    }

    [Fact]
    public async Task Los_acentos_viajan_tal_cual_y_no_como_secuencias_de_escape()
    {
        var catalog = Samples.Catalog();
        var homologated = await Samples.Homologator(catalog, Samples.Options(o => o.AdditionalData = AdditionalDataKeys.All)).HomologateAsync(Samples.Request(Samples.Data()), Cancel);

        var body = Ort06Translator.Default.Translate(homologated.Value).Value.Body;

        body.Should().Contain("Panamericana Sur, Lurín").And.Contain("\"Sí\"");
    }
}
