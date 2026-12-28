using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// La categoría de carga es el tipo de producto de SIL y el tipo de carga, el producto, del mismo grupo de contenedores. La equivalencia
/// de XMS es opcional en los dos: si hay fila vigente, manda; si no, viajan el código y el nombre de SIL sin truncar. Se prueba desde la
/// foto de SIL hasta el cuerpo de ORT-06.
/// </summary>
public sealed class ProductoDeSilTest
{
    private static JsonObject Item(string code, string? name) => new() { ["code"] = code, ["name"] = name };

    private static JsonObject Group(string container, JsonObject? productType, JsonObject? product) => new()
    {
        ["position"] = 1,
        ["status"] = "CURRENT",
        ["containerCount"] = 1,
        ["containerSize"] = Item(container[..2], null),
        ["containerType"] = Item(container[2..], null),
        ["productType"] = productType,
        ["product"] = product,
    };

    private static JsonObject Removed(JsonObject group)
    {
        group["status"] = "REMOVED";
        return group;
    }

    private static async Task<Result<JsonObject>> BodyAsync(InMemoryCatalog catalog, params JsonObject[] groups)
    {
        var photo = Unimar.Xms.TestSupport.SilPhoto.Build(new() { OrderId = "ORD-1", Erp = "SIM-ACC-001", Order = Samples.Data() });
        photo["job"]!["containerGroups"] = new JsonArray([.. groups]);
        var validated = new Ort06Validator(Samples.Options()).Validate(Samples.Request(photo));
        if (validated.IsFailure)
        {
            return Result<JsonObject>.Failure(validated.Error);
        }

        var homologated = await Samples.Homologator(catalog).HomologateAsync(validated.Value, TestContext.Current.CancellationToken);
        return homologated.IsFailure
            ? Result<JsonObject>.Failure(homologated.Error)
            : Result<JsonObject>.Success(JsonNode.Parse(Ort06Translator.Default.Translate(homologated.Value).Value.Body)!.AsObject());
    }

    private static (string? Code, string? Name) Category(Result<JsonObject> body) =>
        (body.Value["categoriaCargaCodigoERP"]?.GetValue<string>(), body.Value["categoriaCargaNombre"]?.GetValue<string>());

    private static (string? Code, string? Name) Type(Result<JsonObject> body) =>
        (body.Value["tipoCargaCodigoERP"]?.GetValue<string>(), body.Value["tipoCargaNombre"]?.GetValue<string>());

    [Fact]
    public async Task Sin_equivalencia_viajan_el_tipo_de_producto_y_el_producto_de_SIL_con_su_codigo_y_su_nombre()
    {
        var body = await BodyAsync(Samples.Catalog(), Group("40RH", Item("REFRIGERADO", "Refrigerado"), Item("PALTA-HASS", "Palta Hass fresca")));

        Category(body).Should().Be(("REFRIGERADO", "Refrigerado"));
        Type(body).Should().Be(("PALTA-HASS", "Palta Hass fresca"));
        body.Value["aireAcondicionado"]!.GetValue<bool>().Should().BeTrue("lo sigue decidiendo el tipo de contenedor");
    }

    [Fact]
    public async Task Con_equivalencia_vigente_manda_la_fila_de_XMS()
    {
        var catalog = Samples.Catalog()
            .WithEquivalence(EquivalenceKind.CargoCategory, new Equivalence("FRUTA", "CAT-9", "Frutas"))
            .WithEquivalence(EquivalenceKind.CargoType, new Equivalence("PALTA-HASS", "TC-9", "Paltas"));

        var body = await BodyAsync(catalog, Group("40RH", Item("FRUTA", "Fruta fresca"), Item("PALTA-HASS", "Palta Hass")));

        Category(body).Should().Be(("CAT-9", "Frutas"));
        Type(body).Should().Be(("TC-9", "Paltas"));
    }

    [Theory]
    [InlineData("Palta Hass fresca 20", "Palta Hass fresca 20")]
    [InlineData("Palta Hass fresca  21", "PALTA-HASS")]
    [InlineData("  Palta Hass  ", "Palta Hass")]
    [InlineData("  ", "PALTA-HASS")]
    [InlineData(null, "PALTA-HASS")]
    public async Task Un_nombre_de_mas_de_20_caracteres_o_ausente_se_reemplaza_por_el_codigo_y_nunca_se_trunca(string? name, string expected)
    {
        var body = await BodyAsync(Samples.Catalog(), Group("40RH", Item("FRUTA", name), Item("PALTA-HASS", name)));

        Type(body).Should().Be(("PALTA-HASS", expected));
        Category(body).Should().Be(("FRUTA", expected == "PALTA-HASS" ? "FRUTA" : expected));
    }

    [Fact]
    public async Task Un_codigo_de_mas_de_20_caracteres_se_rechaza_pidiendo_registrar_una_equivalencia()
    {
        var code = new string('P', 21);

        var body = await BodyAsync(Samples.Catalog(), Group("40RH", Item("FRUTA", "Fruta fresca"), Item(code, "Palta Hass")));

        var error = body.Error.Flatten().Should().ContainSingle().Subject;
        error.Code.Should().Be("ort06.contract.length");
        error.Field.Should().Be("tipoCarga");
        error.Message.Should().Contain($"«{code}»").And.Contain("20 caracteres").And.Contain("registre una equivalencia");
    }

    [Fact]
    public async Task Un_codigo_de_mas_de_20_caracteres_con_equivalencia_vigente_viaja_con_la_fila()
    {
        var code = new string('P', 30);
        var catalog = Samples.Catalog().WithEquivalence(EquivalenceKind.CargoType, new Equivalence(code, "PALTA", "Palta"));

        Type(await BodyAsync(catalog, Group("40RH", Item("FRUTA", "Fruta fresca"), Item(code, "Palta Hass")))).Should().Be(("PALTA", "Palta"));
    }

    [Fact]
    public async Task Sin_producto_o_sin_tipo_de_producto_la_orden_se_rechaza_y_no_se_inventa_un_valor()
    {
        var withoutProduct = await BodyAsync(Samples.Catalog(), Group("40RH", Item("FRUTA", "Fruta fresca"), null));
        var withoutType = await BodyAsync(Samples.Catalog(), Group("40RH", null, null));

        withoutProduct.Error.Flatten().Should().ContainSingle(e => e.Code == "ort06.field.required" && e.Field == "tipoCarga");
        withoutType.Error.Flatten().Select(e => (e.Code, e.Field)).Should().BeEquivalentTo(
            [("ort06.field.required", "tipoCarga"), ("ort06.field.required", "categoriaCarga")]);
    }

    [Fact]
    public async Task Con_varios_grupos_los_dos_datos_salen_del_primer_grupo_vigente_que_trae_tipo_de_producto()
    {
        var body = await BodyAsync(
            Samples.Catalog(),
            Removed(Group("40RH", Item("PESCADO", "Pescado"), Item("ATUN", "Atún"))),
            Group("40RH", null, Item("SUELTO", "Producto sin tipo")),
            Group("40RH", Item("FRUTA", "Fruta fresca"), Item("PALTA-HASS", "Palta Hass")),
            Group("20GP", Item("GRANO", "Grano"), Item("QUINUA", "Quinua")));

        Category(body).Should().Be(("FRUTA", "Fruta fresca"));
        Type(body).Should().Be(("PALTA-HASS", "Palta Hass"), "el producto es el del mismo grupo que el tipo de producto");
    }

    [Fact]
    public async Task Una_carga_seca_lleva_su_producto_real_y_no_lleva_aireAcondicionado()
    {
        var body = await BodyAsync(Samples.Catalog(), Group("20GP", Item("GRANO", "Grano"), Item("QUINUA", "Quinua")));

        Category(body).Should().Be(("GRANO", "Grano"));
        Type(body).Should().Be(("QUINUA", "Quinua"));
        body.Value.ContainsKey("aireAcondicionado").Should().BeFalse();
    }
}
