using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// El mapeo de cliente y transportista de XMS (D-061): llave código SIL con respaldo por RUC de SIL, tablas propias por tercero, rechazo
/// sin fila vigente (nunca viaja el dato de SIL sin mapear), documento del cliente con RUC válido y de hasta 20 caracteres, el del
/// transportista de hasta 20, y la anulación con el documento mapeado. Los rechazos citan la llave de SIL, nunca el documento (S-34).
/// </summary>
public sealed class MapeoDeTercerosTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private static async Task<HomologatedOrder> HomologateAsync(JsonObject data, InMemoryCatalog? catalog = null)
    {
        var result = await Samples.Homologator(catalog ?? Samples.Catalog()).HomologateAsync(Samples.Request(data), Cancel);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        return HomologatedOrderReader.Read(result.Value)!;
    }

    private static Task<Unimar.Xms.Domain.Common.Result<OrderRequest>> RejectAsync(JsonObject data, InMemoryCatalog? catalog = null) =>
        Samples.Homologator(catalog ?? Samples.Catalog()).HomologateAsync(Samples.Request(data), Cancel);

    [Fact]
    public async Task Con_codigo_SIL_el_cliente_y_el_transportista_salen_del_mapeo_por_codigo()
    {
        var catalog = Samples.Catalog();

        var order = await HomologateAsync(Samples.Data(), catalog);

        order.CustomerRuc.Should().Be("20100412447", "el RUC registrado en LOGAWARE para CLI-0001");
        order.CustomerKey.Should().Be(new PartyKey(PartyKeyType.SilCode, "CLI-0001"));
        order.CarrierDocument.Should().Be("20512345671", "el documento registrado en LOGAWARE para TRA-0001");
        order.CarrierKey.Should().Be(new PartyKey(PartyKeyType.SilCode, "TRA-0001"));
        catalog.PartyRequests.Should().HaveCount(2).And.OnlyContain(q => q.Key.Type == PartyKeyType.SilCode, "con código, el RUC de SIL no se mira");
        catalog.PartyRequests.Should().OnlyContain(q => q.Route == new PartyMappingRoute(Samples.Adapter, PartySystems.Sil, PartySystems.Logaware));
        catalog.PartyRequests.Select(q => q.Kind).Should().Equal(PartyKind.Customer, PartyKind.Carrier);
    }

    [Fact]
    public async Task Con_codigo_SIL_el_documento_es_el_del_mapeo_aunque_el_RUC_de_SIL_sea_otro()
    {
        // El cliente del ejemplo del AsyncAPI 0.8.0: SIL lo envía con un RUC (20512345678) que no es el que LOGAWARE tiene registrado.
        var data = Samples.Mutate(d =>
        {
            d["cliente"]!["codigo"] = "CLI-000245";
            d["cliente"]!["ruc"] = "20512345678";
        });

        var order = await HomologateAsync(data);

        order.CustomerRuc.Should().Be("20512345671", "viaja el documento de LOGAWARE, nunca el RUC de SIL");
    }

    [Fact]
    public async Task Sin_codigo_SIL_el_cliente_y_el_transportista_se_buscan_por_su_RUC_de_respaldo()
    {
        var catalog = Samples.Catalog();
        var data = Samples.Mutate(d =>
        {
            d["cliente"]!.AsObject().Remove("codigo");
            d["cliente"]!["ruc"] = "20601234565";
            d["transportista"] = new JsonObject { ["ruc"] = "20601234565" };
        });

        var order = await HomologateAsync(data, catalog);

        order.CustomerRuc.Should().Be("20512345671", "la fila solo con RUC del cliente");
        order.CustomerKey.Should().Be(new PartyKey(PartyKeyType.TaxId, "20601234565"));
        order.CarrierDocument.Should().Be("20601234565", "la fila solo con RUC del transportista");
        catalog.PartyRequests.Should().OnlyContain(q => q.Key.Type == PartyKeyType.TaxId);
    }

    [Fact]
    public async Task Un_codigo_en_blanco_cuenta_como_ausente_y_se_usa_el_RUC()
    {
        var order = await HomologateAsync(Samples.Mutate(d => d["cliente"]!["codigo"] = "  "));

        order.CustomerKey.Should().Be(new PartyKey(PartyKeyType.TaxId, "20100412447"));
        order.CustomerRuc.Should().Be("20100412447");
    }

    [Fact]
    public async Task Un_cliente_sin_mapeo_por_codigo_se_rechaza_aunque_su_RUC_tenga_fila_y_nunca_se_envia_el_RUC_de_SIL()
    {
        var result = await RejectAsync(Samples.Mutate(d => d["cliente"]!["codigo"] = "CLI-DESCONOCIDO"));

        result.Error.Code.Should().Be("ort06.homologation.missing");
        result.Error.Field.Should().Be("cliente");
        result.Error.Message.Should().Contain("código SIL «CLI-DESCONOCIDO»", "con código no se cae al RUC: el código manda (D-061)");
    }

    [Fact]
    public async Task Un_cliente_sin_codigo_cuyo_RUC_no_tiene_fila_se_rechaza_citando_el_RUC_de_SIL()
    {
        var data = Samples.Mutate(d =>
        {
            d["cliente"]!.AsObject().Remove("codigo");
            d["cliente"]!["ruc"] = "20999999990";
        });

        var result = await RejectAsync(data);

        result.Error.Code.Should().Be("ort06.homologation.missing");
        result.Error.Field.Should().Be("cliente");
        result.Error.Message.Should().Contain("RUC de SIL «20999999990»");
    }

    [Fact]
    public async Task Un_transportista_sin_mapeo_se_rechaza_con_su_campo()
    {
        var result = await RejectAsync(Samples.Mutate(d => d["transportista"]!["codigo"] = "TRA-DESCONOCIDO"));

        result.Error.Code.Should().Be("ort06.homologation.missing");
        result.Error.Field.Should().Be("transportista");
        result.Error.Message.Should().Contain("transportista").And.Contain("«TRA-DESCONOCIDO»");
    }

    [Theory]
    [InlineData(PartyKind.Customer, "cliente", "CLI-BAJA")]
    [InlineData(PartyKind.Carrier, "transportista", "TRA-BAJA")]
    public async Task Un_mapeo_dado_de_baja_es_como_si_no_existiera(PartyKind kind, string field, string code)
    {
        var data = Samples.Mutate(d => d[kind == PartyKind.Customer ? "cliente" : "transportista"]!["codigo"] = code);

        var result = await RejectAsync(data);

        result.Error.Code.Should().Be("ort06.homologation.missing");
        result.Error.Field.Should().Be(field);
    }

    [Fact]
    public async Task Un_cliente_mapeado_a_un_RUC_invalido_se_rechaza_sin_citar_el_documento()
    {
        var result = await RejectAsync(Samples.Mutate(d => d["cliente"]!["codigo"] = "CLI-RUCMALO"));

        result.Error.Code.Should().Be("ort06.customer.ruc.invalid");
        result.Error.Field.Should().Be("cliente");
        result.Error.Message.Should().Contain("CLI-RUCMALO").And.NotContain("20100412448", "el documento de LOGAWARE no se cita (S-34)");
    }

    [Fact]
    public async Task Un_documento_de_cliente_mapeado_de_mas_de_20_caracteres_se_rechaza_y_no_se_trunca()
    {
        var catalog = Samples.Catalog().WithParty(PartyKind.Customer, new PartyMapping("CLI-0001", "20100412447", new string('2', 21), "CLIENTE"));

        var result = await RejectAsync(Samples.Data(), catalog);

        result.Error.Code.Should().Be("ort06.contract.length");
        result.Error.Field.Should().Be("cliente");
        result.Error.Message.Should().NotContain(new string('2', 21));
    }

    [Fact]
    public async Task Un_documento_de_transportista_mapeado_de_mas_de_20_caracteres_se_rechaza_y_no_se_trunca()
    {
        var catalog = Samples.Catalog().WithParty(PartyKind.Carrier, new PartyMapping("TRA-0001", "20512345671", new string('9', 21), "TRANSPORTES"));

        var result = await RejectAsync(Samples.Data(), catalog);

        result.Error.Code.Should().Be("ort06.contract.length");
        result.Error.Field.Should().Be("transportista");
        result.Error.Message.Should().Contain("TRA-0001").And.NotContain(new string('9', 21), "el documento no se cita (S-34)");
    }

    [Fact]
    public async Task El_documento_del_transportista_no_tiene_que_ser_un_RUC()
    {
        var catalog = Samples.Catalog().WithParty(PartyKind.Carrier, new PartyMapping("TRA-0001", "20512345671", "CE-001234567", "TRANSPORTISTA EXTRANJERO"));

        (await HomologateAsync(Samples.Data(), catalog)).CarrierDocument.Should().Be("CE-001234567");
    }

    [Fact]
    public async Task Sin_transportista_no_se_consulta_su_tabla_ni_se_envia()
    {
        var catalog = Samples.Catalog();

        var order = await HomologateAsync(Samples.Mutate(d => d.Remove("transportista")), catalog);

        order.CarrierDocument.Should().BeNull();
        order.CarrierKey.Should().BeNull();
        catalog.PartyRequests.Should().ContainSingle().Which.Kind.Should().Be(PartyKind.Customer);
        var header = JsonNode.Parse(Ort06Translator.Default.Translate(Samples.Request(JsonNode.Parse(JsonSerializer.Serialize(order, Ort06OrderDataReader.Options))!.AsObject())).Value.Body)!["cabecera"]![0]!.AsObject();
        header.ContainsKey("transportistaDctoIdentidadNumero").Should().BeFalse();
    }

    [Fact]
    public async Task Con_transportista_viaja_su_documento_mapeado()
    {
        var order = await HomologateAsync(Samples.Data());

        var header = JsonNode.Parse(Ort06Translator.Default.Translate(Samples.Request(JsonNode.Parse(JsonSerializer.Serialize(order, Ort06OrderDataReader.Options))!.AsObject())).Value.Body)!["cabecera"]![0]!.AsObject();

        header["clienteDctoIdentidadNumero"]!.GetValue<string>().Should().Be("20100412447");
        header["transportistaDctoIdentidadNumero"]!.GetValue<string>().Should().Be("20512345671");
    }

    [Fact]
    public async Task Un_cliente_y_un_transportista_sin_mapeo_se_listan_juntos_con_las_equivalencias_que_faltan()
    {
        var catalog = Samples.Catalog().Without(EquivalenceKind.CostCenter, "CALLAO");
        var data = Samples.Mutate(d =>
        {
            d["cliente"]!["codigo"] = "CLI-X";
            d["transportista"]!["codigo"] = "TRA-X";
        });

        var result = await RejectAsync(data, catalog);

        result.Error.Flatten().Select(e => e.Field).Should().BeEquivalentTo("cliente", "transportista", "centroCosto");
    }

    [Fact]
    public async Task La_anulacion_solo_mapea_el_cliente_y_deja_su_documento_de_LOGAWARE_y_el_motivo()
    {
        var catalog = Samples.Catalog();
        var cancel = Samples.Request(Samples.CancelData(" Cliente cancela ", code: "CLI-000245", ruc: "20512345678"), OrderAction.Cancel);

        var result = await Samples.Homologator(catalog).HomologateAsync(cancel, Cancel);

        var homologated = result.Value.Data!.Value.Deserialize<HomologatedCancellation>(Ort06OrderDataReader.Options)!;
        homologated.CustomerDocument.Should().Be("20512345671", "el documento mapeado, no el RUC de SIL");
        homologated.CustomerKey.Should().Be(new PartyKey(PartyKeyType.SilCode, "CLI-000245"));
        homologated.CancelReason.Should().Be(" Cliente cancela ");
        catalog.EquivalenceQueries.Should().Be(0, "la anulación no homologa catálogos");
        catalog.LocationQueries.Should().Be(0);
        catalog.PartyRequests.Should().ContainSingle().Which.Kind.Should().Be(PartyKind.Customer);
        var header = JsonNode.Parse(Ort06Translator.Default.Translate(result.Value).Value.Body)!["cabecera"]![0]!;
        header["clienteDctoIdentidadNumero"]!.GetValue<string>().Should().Be("20512345671");
    }

    [Fact]
    public async Task La_anulacion_por_RUC_de_respaldo_usa_tambien_el_documento_mapeado()
    {
        var cancel = Samples.Request(Samples.CancelData(code: null, ruc: "20601234565"), OrderAction.Cancel);

        var result = await Samples.Homologator(Samples.Catalog()).HomologateAsync(cancel, Cancel);

        result.Value.Data!.Value.Deserialize<HomologatedCancellation>(Ort06OrderDataReader.Options)!.CustomerDocument.Should().Be("20512345671");
    }

    [Fact]
    public async Task La_anulacion_de_un_cliente_sin_mapeo_o_con_RUC_mal_mapeado_se_rechaza()
    {
        var unmapped = await Samples.Homologator(Samples.Catalog()).HomologateAsync(Samples.Request(Samples.CancelData(code: "CLI-DESCONOCIDO"), OrderAction.Cancel), Cancel);
        var badRuc = await Samples.Homologator(Samples.Catalog()).HomologateAsync(Samples.Request(Samples.CancelData(code: "CLI-RUCMALO"), OrderAction.Cancel), Cancel);

        unmapped.Error.Code.Should().Be("ort06.homologation.missing");
        unmapped.Error.Field.Should().Be("cliente");
        badRuc.Error.Code.Should().Be("ort06.customer.ruc.invalid");
    }

    public static TheoryData<string?, string?, PartyKey> Keys => new()
    {
        { "CLI-1", "20100412447", new PartyKey(PartyKeyType.SilCode, "CLI-1") },
        { null, "20100412447", new PartyKey(PartyKeyType.TaxId, "20100412447") },
        { " ", "20100412447", new PartyKey(PartyKeyType.TaxId, "20100412447") },
    };

    [Theory]
    [MemberData(nameof(Keys))]
    public void La_llave_es_el_codigo_si_lo_hay_y_si_no_el_RUC(string? code, string? ruc, PartyKey expected)
    {
        PartyKey.Of(code, ruc).Should().Be(expected);
    }

    [Fact]
    public void Sin_codigo_ni_RUC_no_hay_llave()
    {
        PartyKey.Of(null, " ").Should().BeNull();
    }
}
