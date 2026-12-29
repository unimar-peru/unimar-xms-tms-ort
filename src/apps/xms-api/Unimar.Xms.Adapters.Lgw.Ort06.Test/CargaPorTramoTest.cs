using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// La regla de LOGAWARE para la carga (rechazo real en UNITST: «La cantidad distribuida de … no coincide de la cantidad total de la
/// carga.»): por nombre, la suma de cantidad, peso y volumen de <c>planes[].cargas[]</c> es la de <c>cargas[]</c>. El tramo 1 lleva el
/// contenedor vacío y el tramo 2 el lleno, cada uno con su propia carga.
/// </summary>
public sealed class CargaPorTramoTest
{
    private static async Task<JsonObject> OrderAsync(JsonArray containers, Ort06Options? options = null)
    {
        var request = Samples.Request(Samples.Mutate(d => d["contenedores"] = containers));
        var homologated = await Samples.Homologator(Samples.Catalog(), options).HomologateAsync(request, TestContext.Current.CancellationToken);
        return JsonNode.Parse(Ort06Translator.Default.Translate(homologated.Value).Value.Body)!.AsObject();
    }

    private static JsonObject Container(string iso, int quantity, decimal? weight = null)
    {
        var line = new JsonObject { ["tipoIso"] = iso, ["cantidad"] = quantity };
        if (weight is { } declared)
        {
            line["pesoKg"] = declared;
        }

        return line;
    }

    private static Line[] Lines(JsonNode? cargo) =>
    [
        .. cargo!.AsArray().Select(c => new Line(
            c!["nombre"]!.GetValue<string>(), c["cantidad"]!.GetValue<int>(), c["peso"]!.GetValue<decimal>(), c["volumen"]!.GetValue<decimal>())),
    ];

    // Los totales por nombre, calculados aquí aparte para no comprobar el adaptador consigo mismo.
    private static Line[] Totals(IEnumerable<Line> lines) =>
        [.. lines.GroupBy(l => l.Name).Select(g => new Line(g.Key, g.Sum(l => l.Quantity), g.Sum(l => l.Weight), g.Sum(l => l.Volume)))];

    private static void ShouldBalance(JsonObject order)
    {
        var distributed = Totals(order["planes"]!.AsArray().SelectMany(leg => Lines(leg!["cargas"])));

        Lines(order["cargas"]).Should().BeEquivalentTo(distributed, "LOGAWARE exige que lo repartido por nombre sume el total de la carga");
        OrtContract.Check(JsonDocument.Parse(order.ToJsonString()).RootElement).Should().BeEmpty("el cuerpo sigue cumpliendo el esquema del Swagger");
    }

    public static TheoryData<string, string> Cases => new()
    {
        { "una línea", """[{"tipoIso":"40RH","cantidad":1}]""" },
        { "cantidad mayor que uno", """[{"tipoIso":"40RH","cantidad":7}]""" },
        { "varias líneas", """[{"tipoIso":"40RH","cantidad":2},{"tipoIso":"20GP","cantidad":3}]""" },
        { "dos líneas del mismo tipo", """[{"tipoIso":"40RH","cantidad":2,"pesoKg":41000.55},{"tipoIso":"20GP","cantidad":1},{"tipoIso":"40rh","cantidad":1}]""" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Lo_repartido_en_los_tramos_suma_el_total_de_cada_carga(string caso, string containers)
    {
        caso.Should().NotBeEmpty();

        ShouldBalance(await OrderAsync(JsonNode.Parse(containers)!.AsArray()));
    }

    [Fact]
    public async Task El_tramo_1_lleva_el_contenedor_vacio_y_el_tramo_2_el_lleno()
    {
        var order = await OrderAsync([Container("40RH", 1)]);

        Lines(order["planes"]![0]!["cargas"]).Should().Equal(new Line("Contenedor 40RH Vacio", 1, 20000m, 67.3m));
        Lines(order["planes"]![1]!["cargas"]).Should().Equal(new Line("Contenedor 40RH Lleno", 1, 20000m, 67.3m));
        Lines(order["cargas"]).Should().Equal(new Line("Contenedor 40RH Vacio", 1, 20000m, 67.3m), new Line("Contenedor 40RH Lleno", 1, 20000m, 67.3m));
    }

    [Fact]
    public async Task Dos_lineas_del_mismo_tipo_viajan_como_una_sola_carga_sumada()
    {
        var order = await OrderAsync([Container("40RH", 2, 41000.55m), Container("40rh", 1)]);

        Lines(order["cargas"]).Should().Equal(new Line("Contenedor 40RH Vacio", 3, 61000.55m, 201.9m), new Line("Contenedor 40RH Lleno", 3, 61000.55m, 201.9m));
        Lines(order["planes"]![0]!["cargas"]).Should().ContainSingle();
        Lines(order["planes"]![1]!["cargas"]).Should().ContainSingle();
    }

    [Fact]
    public async Task Con_peso_de_vacio_configurado_el_tramo_1_pesa_ese_valor_por_la_cantidad_y_el_volumen_no_cambia()
    {
        var options = Samples.Options(o => o.ContainerSpecs["40RH"].EmptyWeightKg = 4500.25m);

        var order = await OrderAsync([Container("40RH", 3), Container("20GP", 1)], options);

        Lines(order["planes"]![0]!["cargas"]).Should().Equal(
            [new Line("Contenedor 40RH Vacio", 3, 13500.75m, 201.9m), new Line("Contenedor 20GP Vacio", 1, 18000m, 33.2m)], "20GP no tiene peso de vacío: usa el del lleno");
        Lines(order["planes"]![1]!["cargas"]).Should().Equal(new Line("Contenedor 40RH Lleno", 3, 60000m, 201.9m), new Line("Contenedor 20GP Lleno", 1, 18000m, 33.2m));
        ShouldBalance(order);
    }

    [Fact]
    public async Task El_peso_declarado_en_la_orden_es_el_del_lleno_y_el_vacio_usa_el_configurado_o_ese_mismo()
    {
        var configured = await OrderAsync([Container("40RH", 2, 52000.5m)], Samples.Options(o => o.ContainerSpecs["40RH"].EmptyWeightKg = 4500m));
        var unset = await OrderAsync([Container("40RH", 2, 52000.5m)]);

        Lines(configured["cargas"]).Select(l => l.Weight).Should().Equal(9000m, 52000.5m);
        Lines(unset["cargas"]).Select(l => l.Weight).Should().Equal(52000.5m, 52000.5m);
    }

    // La foto de ServiceOrderSent: SIL manda el tamaño y el tipo por separado («20» y «RF»), sin peso ni volumen.
    private static OrderRequest Sent(string iso) =>
        Samples.Sent(Samples.Mutate(d => d["contenedores"] = new JsonArray(Container(iso, 2))));

    [Fact]
    public async Task Una_orden_20RF_de_SIL_llega_al_cuerpo_con_su_ficha()
    {
        var options = Samples.Options(o => o.ContainerSpecs["20RF"] = new ContainerSpec { NominalVolumeM3 = 28.3m, EstimatedWeightKg = 27500m, EmptyWeightKg = 3100m });

        var validated = new Ort06Validator(options).Validate(Sent("20RF"));
        validated.IsSuccess.Should().BeTrue(validated.IsFailure ? validated.Error.Message : string.Empty);
        var homologated = await Samples.Homologator(Samples.Catalog(), options).HomologateAsync(validated.Value, TestContext.Current.CancellationToken);
        homologated.IsSuccess.Should().BeTrue(homologated.IsFailure ? homologated.Error.Message : string.Empty);
        var order = JsonNode.Parse(Ort06Translator.Default.Translate(homologated.Value).Value.Body)!.AsObject();

        Lines(order["planes"]![0]!["cargas"]).Should().Equal(new Line("Contenedor 20RF Vacio", 2, 6200m, 56.6m));
        Lines(order["planes"]![1]!["cargas"]).Should().Equal(new Line("Contenedor 20RF Lleno", 2, 55000m, 56.6m));
        order["aireAcondicionado"]!.GetValue<bool>().Should().BeTrue("RF es refrigerado");
        ShouldBalance(order);
    }

    [Fact]
    public void Un_tipo_sin_ficha_se_rechaza_antes_de_llamar_a_LOGAWARE_por_peso_y_por_volumen()
    {
        var result = new Ort06Validator(Samples.Options()).Validate(Sent("99ZZ"));

        result.IsFailure.Should().BeTrue();
        result.Error.Flatten().Select(e => e.Code).Should().BeEquivalentTo("ort06.cargo.weight.missing", "ort06.cargo.volume.missing");
    }

    private sealed record Line(string Name, int Quantity, decimal Weight, decimal Volume);
}
