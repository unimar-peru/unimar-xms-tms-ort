using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Homologation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>H-06 (b): los códigos de SIL tienen tope de 64 (la columna <c>SilCode</c>) y un rechazo nunca cita más que eso.</summary>
public sealed class CodigosDeSilAcotadosTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private static readonly Ort06Validator Validator = new(Samples.Options());

    public static TheoryData<string> Fields => new()
    {
        "tipoCarga", "categoriaCarga", "centroCosto", "tipoServicio", "unidad",
        "ubicaciones.depositoTemporal", "ubicaciones.planta", "ubicaciones.terminal",
    };

    private static void Put(JsonObject data, string path, string value)
    {
        var parts = path.Split('.');
        var node = data;
        foreach (var part in parts[..^1])
        {
            node = node[part]!.AsObject();
        }

        node[parts[^1]] = value;
    }

    [Theory]
    [MemberData(nameof(Fields))]
    public void Un_codigo_de_64_caracteres_cabe_y_uno_de_65_se_rechaza_con_su_campo(string field)
    {
        var fits = Validator.ValidateModel(Samples.Request(Samples.Mutate(d => Put(d, field, new string('A', 64)))));
        var tooLong = Validator.ValidateModel(Samples.Request(Samples.Mutate(d => Put(d, field, new string('A', 65))))).Error;

        fits.IsSuccess.Should().BeTrue();
        tooLong.Flatten().Should().ContainSingle(e => e.Code == "ort06.field.length" && e.Field == field);
        tooLong.Flatten().Single().Message.Should().NotContain("AAAA", "el mensaje no repite el valor recibido");
    }

    [Fact]
    public void Un_codigo_enorme_produce_un_rechazo_pequeno()
    {
        var huge = new string('Z', 1_000_000);
        var data = Samples.Mutate(d =>
        {
            foreach (var field in new[] { "tipoCarga", "categoriaCarga", "centroCosto", "tipoServicio", "unidad" })
            {
                d[field] = huge;
            }
        });

        var error = Validator.ValidateModel(Samples.Request(data)).Error;

        error.Flatten().Should().HaveCount(5);
        error.Message.Length.Should().BeLessThan(2_000);
    }

    [Fact]
    public async Task Al_citar_un_codigo_sin_equivalencia_el_mensaje_lo_recorta_a_64_caracteres()
    {
        var huge = new string('Q', 5_000);
        var catalog = Samples.Catalog();
        var data = Samples.Mutate(d => d["tipoCarga"] = huge);
        var homologator = new Ort06Homologator(catalog, catalog, Samples.Options());

        var result = await homologator.HomologateAsync(Samples.Request(data), Cancel);

        result.Error.Code.Should().Be("ort06.homologation.missing");
        result.Error.Message.Should().Contain(new string('Q', 64) + "…").And.NotContain(new string('Q', 65));
    }

    [Fact]
    public async Task Al_citar_un_lugar_sin_proyeccion_el_mensaje_lo_recorta_a_64_caracteres()
    {
        var catalog = Samples.Catalog();
        var data = Samples.Mutate(d => d["ubicaciones"]!["planta"] = new string('P', 5_000));
        var homologator = new Ort06Homologator(catalog, catalog, Samples.Options());

        var result = await homologator.HomologateAsync(Samples.Request(data), Cancel);

        result.Error.Flatten().Should().Contain(e => e.Code == "ort06.location.missing" && e.Message.Length < 300);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("ABC", "ABC")]
    public void La_cita_de_un_valor_corto_o_nulo_no_se_altera(string? value, string expected)
    {
        QuotedValue.Of(value).Should().Be(expected);
        QuotedValue.Of(new string('x', 64)).Should().HaveLength(64);
        QuotedValue.Of(new string('x', 65)).Should().HaveLength(65).And.EndWith("…");
    }
}
