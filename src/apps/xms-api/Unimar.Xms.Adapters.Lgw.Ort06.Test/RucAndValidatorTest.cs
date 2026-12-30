using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Orders;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>Validar antes de llamar (RF-XMS-003, CA-XMS-004 y 005): reglas pequeñas, todas las faltas juntas y ninguna llamada.</summary>
public sealed class RucAndValidatorTest
{
    private static readonly Ort06Validator Validator = new(Samples.Options());

    [Theory]
    [InlineData("20100412447", true)]
    [InlineData("20512345671", true)]
    [InlineData("20100412448", false)]
    [InlineData("2010041244", false)]
    [InlineData("201004124477", false)]
    [InlineData("2010041244A", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void El_RUC_exige_once_digitos_y_digito_verificador(string? text, bool expected)
    {
        Ruc.IsValid(text).Should().Be(expected);
    }

    [Fact]
    public void Una_orden_completa_pasa_todas_las_reglas()
    {
        Validator.ValidateModel(Samples.Request(Samples.Data())).IsSuccess.Should().BeTrue();
    }

    public static TheoryData<string, string, Action<JsonObject>> Faults => new()
    {
        { "sin cliente", "ort06.field.required", d => d.Remove("cliente") },
        { "cliente sin código ni RUC", "ort06.field.required", d => { d["cliente"]!.AsObject().Remove("codigo"); d["cliente"]!.AsObject().Remove("ruc"); } },
        { "código de cliente de más de 64", "ort06.field.length", d => d["cliente"]!["codigo"] = new string('C', 65) },
        { "RUC de cliente de más de 20", "ort06.field.length", d => d["cliente"]!["ruc"] = new string('2', 21) },
        { "transportista sin código ni RUC", "ort06.field.required", d => d["transportista"] = new JsonObject() },
        { "código de transportista de más de 64", "ort06.field.length", d => d["transportista"]!["codigo"] = new string('T', 65) },
        { "RUC de transportista de más de 20", "ort06.field.length", d => d["transportista"]!["ruc"] = new string('2', 21) },
        { "operación no soportada", "ort06.operation.unsupported", d => d["tipoOperacion"] = "IMPO" },
        { "tipo de carga vacío", "ort06.field.required", d => d["tipoCarga"] = " " },
        { "categoría ausente", "ort06.field.required", d => d.Remove("categoriaCarga") },
        { "centro de costo ausente", "ort06.field.required", d => d.Remove("centroCosto") },
        { "prioridad inválida", "ort06.priority.invalid", d => d["prioridad"] = "URGENTE" },
        { "valor menor a 1", "ort06.value.range", d => d["valorReferencial"] = 0.5 },
        { "sin contenedores", "ort06.cargo.missing", d => d.Remove("contenedores") },
        { "lista de contenedores vacía", "ort06.cargo.missing", d => d["contenedores"] = new JsonArray() },
        { "tipo ISO ausente", "ort06.cargo.type.missing", d => d["contenedores"]![1]!.AsObject().Remove("tipoIso") },
        { "cantidad cero", "ort06.cargo.quantity.invalid", d => d["contenedores"]![0]!["cantidad"] = 0 },
        { "cantidad de más de 8 dígitos", "ort06.cargo.quantity.invalid", d => d["contenedores"]![0]!["cantidad"] = 100_000_000 },
        { "peso en cero", "ort06.cargo.weight.invalid", d => d["contenedores"]![0]!["pesoKg"] = 0 },
        { "peso negativo", "ort06.cargo.weight.invalid", d => d["contenedores"]![0]!["pesoKg"] = -5 },
        { "peso que no cabe en NUMERIC(12,2)", "ort06.cargo.weight.invalid", d => d["contenedores"]![0]!["pesoKg"] = 99_999_999_999m },
        { "peso ausente y sin estimado para el tipo", "ort06.cargo.weight.missing", d => d["contenedores"]![1]!["tipoIso"] = "40HC" },
        { "volumen en cero", "ort06.cargo.volume.invalid", d => d["contenedores"]![0]!["volumenM3"] = 0 },
        { "volumen que no cabe en NUMERIC(8,2)", "ort06.cargo.volume.invalid", d => d["contenedores"]![0]!["volumenM3"] = 1_000_000 },
        { "volumen ausente y sin capacidad nominal", "ort06.cargo.volume.missing", d => { d["contenedores"]![1]!["tipoIso"] = "45G1"; d["contenedores"]![1]!["pesoKg"] = 1000; } },
        { "depósito sin código", "ort06.field.required", d => d["ubicaciones"]!.AsObject().Remove("depositoTemporal") },
        { "terminal sin código", "ort06.field.required", d => d["ubicaciones"]!["terminal"] = "" },
        { "sin ubicaciones", "ort06.field.required", d => d.Remove("ubicaciones") },
        { "sin cita de retiro", "ort06.field.required", d => d["citas"]!.AsObject().Remove("retiroVacio") },
        { "cita de llenado sin inicio", "ort06.field.required", d => d["citas"]!["llenado"] = new JsonObject() },
        { "sin citas", "ort06.field.required", d => d.Remove("citas") },
        { "llenado antes del retiro", "ort06.schedule.incoherent", d => d["citas"]!["llenado"]!["inicio"] = "2026-12-01T12:00:00Z" },
        { "ingreso a puerto antes del llenado", "ort06.schedule.incoherent", d => d["citas"]!["ingresoPuerto"]!["inicio"] = "2026-12-01T17:00:00Z" },
        { "ingreso a puerto después del cut-off", "ort06.schedule.incoherent", d => d["citas"]!["cutOff"] = "2026-12-02T13:00:00Z" },
        { "booking de más de 100", "ort06.field.length", d => d["booking"] = new string('B', 101) },
        { "notas de más de 500", "ort06.field.length", d => d["notas"] = new string('n', 501) },
        { "contacto con nombre largo", "ort06.field.length", d => d["cliente"]!["contacto"]!["nombre"] = new string('N', 21) },
        { "correo largo", "ort06.field.length", d => d["cliente"]!["contacto"]!["correo"] = new string('c', 61) },
        { "sin datos marítimos", "ort06.field.required", d => d.Remove("maritimo") },
        { "sin puerto de embarque", "ort06.field.required", d => d["maritimo"]!["pol"] = " " },
        { "puerto de embarque sin aduana configurada", "ort06.customs.office.missing", d => d["maritimo"]!["pol"] = "PEMRI" },
    };

    [Theory]
    [MemberData(nameof(Faults))]
    public void Cada_falta_rechaza_con_su_codigo_sin_llamar_a_nadie(string caso, string code, Action<JsonObject> change)
    {
        var result = Validator.ValidateModel(Samples.Request(Samples.Mutate(change)));

        result.IsFailure.Should().BeTrue(caso);
        result.Error.Code.Should().Be(code, caso);
    }

    [Fact]
    public void Un_dato_adicional_largo_solo_rechaza_la_orden_si_se_envia()
    {
        var request = Samples.Request(Samples.Mutate(d => d["maritimo"]!["nave"] = new string('v', 201)));
        var withoutVessel = new Ort06Validator(Samples.Options(o => o.AdditionalData = ["dato01", "dato02"]));

        withoutVessel.ValidateModel(request).IsSuccess.Should().BeTrue("la nave no viaja");
        Validator.ValidateModel(request).Error.Field.Should().Be("maritimo.nave", "por omisión viaja");
    }

    [Fact]
    public void El_rechazo_lista_todas_las_faltas_juntas_y_no_solo_la_primera()
    {
        var data = Samples.Mutate(d =>
        {
            d["cliente"]!.AsObject().Remove("codigo");
            d["cliente"]!.AsObject().Remove("ruc");
            d.Remove("centroCosto");
            d["contenedores"]![0]!["cantidad"] = 0;
        });

        var error = Validator.ValidateModel(Samples.Request(data)).Error;

        error.Code.Should().Be("ort06.field.required");
        error.Message.Should().Contain("cliente").And.Contain("centroCosto").And.Contain("contenedores[1]");
        error.Flatten().Select(e => e.Code).Should().Contain(["ort06.field.required", "ort06.cargo.quantity.invalid"]);
        error.Flatten().Should().Contain(e => e.Code == "ort06.field.required" && e.Field == "cliente");
        error.Flatten().Should().Contain(e => e.Code == "ort06.field.required" && e.Field == "centroCosto");
    }

    [Fact]
    public void Sin_erpCodigo_o_con_uno_de_mas_de_20_caracteres_se_rechaza()
    {
        Validator.ValidateModel(Samples.Request(Samples.Data(), erp: null)).Error.Code.Should().Be("ort06.erp.missing");
        Validator.ValidateModel(Samples.Request(Samples.Data(), erp: new string('E', 21))).Error.Code.Should().Be("ort06.erp.length");
        Validator.ValidateModel(Samples.Request(Samples.Data(), erp: new string('E', 20))).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Una_orden_sin_data_o_con_data_que_no_es_un_objeto_se_rechaza_como_ilegible()
    {
        Validator.ValidateModel(Samples.Request(data: null)).Error.Code.Should().Be("ort06.data.unreadable");
        var notObject = Samples.Request() with { Data = System.Text.Json.JsonDocument.Parse("[1]").RootElement };
        Validator.ValidateModel(notObject).Error.Code.Should().Be("ort06.data.unreadable");
        var wrongShape = Samples.Request() with { Data = System.Text.Json.JsonDocument.Parse("""{"contenedores":"no"}""").RootElement };
        Validator.ValidateModel(wrongShape).Error.Code.Should().Be("ort06.data.unreadable");
    }

    [Fact]
    public void Un_peso_ausente_se_acepta_si_hay_peso_estimado_y_un_volumen_ausente_si_hay_capacidad_nominal()
    {
        var data = Samples.Mutate(d => d["contenedores"] = new JsonArray(new JsonObject { ["tipoIso"] = "40RH", ["cantidad"] = 3 }));

        Validator.ValidateModel(Samples.Request(data)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void La_anulacion_exige_la_clave_el_cliente_y_lo_que_hace_falta_para_armar_la_orden_entera()
    {
        static OrderRequest Cancel(JsonObject data, string? erp = "SIM-ACC-001") =>
            Samples.Request(data, OrderAction.Cancel, erp) with { SenderEmail = Unimar.Xms.TestSupport.SilPhoto.CancellerEmail };

        Validator.ValidateModel(Cancel(Samples.CancelData("cliente cancela", code: null))).IsSuccess.Should().BeTrue();
        Validator.ValidateModel(Cancel(Samples.CancelData(ruc: null))).IsSuccess.Should().BeTrue();
        Validator.ValidateModel(Cancel(Samples.CancelData(), erp: null)).Error.Code.Should().Be("ort06.erp.missing");
        Validator.ValidateModel(Cancel(new JsonObject())).Error.Flatten().Select(e => e.Field)
            .Should().Contain(["cliente", "centroCosto", "ubicaciones.planta", "citas.llenado"]);
    }

    [Fact]
    public void La_validacion_no_mira_el_digito_verificador_del_RUC_de_SIL_porque_lo_comprueba_la_homologacion()
    {
        var data = Samples.Mutate(d => d["cliente"]!["ruc"] = "20100412448");

        Validator.ValidateModel(Samples.Request(data)).IsSuccess.Should().BeTrue("con fila vigente viaja el RUC de la fila: solo la homologación sabe cuál comprobar (D-061)");
    }

    [Fact]
    public void Un_motivo_de_anulacion_demasiado_largo_se_rechaza()
    {
        var cancel = Samples.Request(Samples.CancelData(new string('m', 501)), OrderAction.Cancel) with { SenderEmail = Unimar.Xms.TestSupport.SilPhoto.CancellerEmail };

        Validator.ValidateModel(cancel).Error.Code.Should().Be("ort06.cancel.reason.length");
    }

    [Fact]
    public void La_validacion_rechaza_argumentos_nulos()
    {
        FluentActions.Invoking(() => Validator.Validate(null!)).Should().Throw<ArgumentNullException>();
    }
}
