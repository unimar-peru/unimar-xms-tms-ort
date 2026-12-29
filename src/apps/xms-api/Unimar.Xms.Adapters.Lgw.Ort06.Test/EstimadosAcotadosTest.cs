using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>H-07: el peso y el volumen estimados (por contenedor × cantidad) también deben caber en NUMERIC(12,2) y (8,2).</summary>
public sealed class EstimadosAcotadosTest
{
    private static Ort06Validator ValidatorWith(decimal weightPerUnit, decimal volumePerUnit) => new(Samples.Options(o =>
        o.ContainerSpecs["EST"] = new ContainerSpec { EstimatedWeightKg = weightPerUnit, NominalVolumeM3 = volumePerUnit }));

    private static Unimar.Xms.Application.Orders.OrderRequest Order(int quantity) => Samples.Request(Samples.Mutate(d =>
        d["contenedores"] = new JsonArray(new JsonObject { ["tipoIso"] = "EST", ["cantidad"] = quantity })));

    [Theory]
    [InlineData(25_000, 399_999)]   // 9.999.975.000 kg: cabe
    [InlineData(1, 99_999_999)]     // cantidad máxima con 1 kg
    public void Un_peso_estimado_justo_dentro_del_limite_se_acepta(int kilosPerUnit, int quantity)
    {
        ValidatorWith(kilosPerUnit, 0.01m).ValidateModel(Order(quantity)).IsSuccess.Should().BeTrue();
    }

    [Theory]
    [InlineData(25_000, 400_000)]      // 10.000.000.000 kg: justo por encima
    [InlineData(25_000, 99_999_999)]   // el caso de la auditoría
    public void Un_peso_estimado_por_encima_del_limite_se_rechaza_con_su_linea(int kilosPerUnit, int quantity)
    {
        var error = ValidatorWith(kilosPerUnit, 0.01m).ValidateModel(Order(quantity)).Error;

        error.Flatten().Should().ContainSingle(e => e.Code == "ort06.cargo.weight.invalid" && e.Field == "contenedores[1]");
    }

    [Fact]
    public void Un_peso_estimado_exactamente_en_el_limite_se_acepta_y_un_centimo_mas_se_rechaza()
    {
        ValidatorWith(9_999_999_999.99m, 0.01m).ValidateModel(Order(1)).IsSuccess.Should().BeTrue();
        ValidatorWith(5_000_000_000m, 0.01m).ValidateModel(Order(2)).IsSuccess.Should().BeFalse();
        ValidatorWith(9_999_999_999.995m, 0.01m).ValidateModel(Order(1)).IsSuccess.Should().BeFalse();
    }

    [Theory]
    [InlineData(999_999.99, 1, true)]
    [InlineData(1_000_000, 1, false)]
    [InlineData(10, 99_999, true)]      // 999.990 m3
    [InlineData(10, 100_000, false)]    // 1.000.000 m3
    [InlineData(76.3, 99_999_999, false)]
    public void El_volumen_estimado_se_acota_igual(double cubicMetres, int quantity, bool accepted)
    {
        var result = ValidatorWith(1m, (decimal)cubicMetres).ValidateModel(Order(quantity));

        result.IsSuccess.Should().Be(accepted);
        if (!accepted)
        {
            result.Error.Flatten().Should().ContainSingle(e => e.Code == "ort06.cargo.volume.invalid" && e.Field == "contenedores[1]");
        }
    }

    [Fact]
    public void Con_peso_y_volumen_declarados_no_se_aplica_el_estimado()
    {
        var order = Samples.Request(Samples.Mutate(d => d["contenedores"] = new JsonArray(
            new JsonObject { ["tipoIso"] = "EST", ["cantidad"] = 99_999_999, ["pesoKg"] = 1, ["volumenM3"] = 1 })));

        ValidatorWith(25_000m, 76.3m).ValidateModel(order).IsSuccess.Should().BeTrue();
    }

    [Theory]
    [InlineData(399_999, true)]
    [InlineData(400_000, false)]    // 10.000.000.000 kg: justo por encima
    public void El_peso_de_los_vacios_se_acota_igual_aunque_el_peso_venga_declarado(int quantity, bool accepted)
    {
        var validator = new Ort06Validator(Samples.Options(o => o.ContainerSpecs["EST"] = new ContainerSpec { NominalVolumeM3 = 0.01m, EmptyWeightKg = 25_000m }));
        var order = Samples.Request(Samples.Mutate(d => d["contenedores"] = new JsonArray(new JsonObject { ["tipoIso"] = "EST", ["cantidad"] = quantity, ["pesoKg"] = 1 })));

        var result = validator.ValidateModel(order);

        result.IsSuccess.Should().Be(accepted);
        if (!accepted)
        {
            result.Error.Flatten().Should().ContainSingle(e => e.Code == "ort06.cargo.weight.invalid" && e.Field == "contenedores[1]");
        }
    }

    [Fact]
    public void Una_cantidad_invalida_solo_reporta_la_cantidad_y_no_el_producto()
    {
        var error = ValidatorWith(25_000m, 76.3m).ValidateModel(Order(100_000_000)).Error;

        error.Flatten().Select(e => e.Code).Should().BeEquivalentTo("ort06.cargo.quantity.invalid");
    }
}
