using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// <c>ftlltl</c> sale del tipo de embarque elegido en SIL (F-008): «L» para los códigos de carga consolidada de la configuración y el valor
/// por omisión para los demás. Nunca rechaza la orden.
/// </summary>
public sealed class TipoDeEmbarqueTest
{
    private static async Task<string> ModalityAsync(string? shipmentType, Ort06Options options)
    {
        var photo = Unimar.Xms.TestSupport.SilPhoto.Build(new() { OrderId = "ORD-1", Erp = "SIM-ACC-001", Order = Samples.Data() });
        photo["job"]!["shipmentType"] = shipmentType is null ? null : new JsonObject { ["code"] = shipmentType, ["name"] = "Nombre" };
        var validated = new Ort06Validator(options).Validate(Samples.Request(photo)).Value;
        var homologated = (await Samples.Homologator(Samples.Catalog(), options).HomologateAsync(validated, TestContext.Current.CancellationToken)).Value;
        return JsonNode.Parse(Ort06Translator.Default.Translate(homologated).Value.Body)!["ftlltl"]!.GetValue<string>();
    }

    private static Ort06Options Options() => Samples.Options(o => o.ConsolidatedShipmentTypes = ["LCL", "CONS-AEREO"]);

    [Theory]
    [InlineData("LCL", "L")]
    [InlineData(" lcl ", "L")]
    [InlineData("CONS-AEREO", "L")]
    [InlineData("FCL", "F")]
    [InlineData("FCL-LCL", "F")]
    [InlineData("LCL-LCL", "F")]
    [InlineData("RORO", "F")]
    [InlineData("CODIGO-NUEVO", "F")]
    [InlineData(" ", "F")]
    [InlineData(null, "F")]
    public async Task Solo_los_codigos_configurados_como_consolidados_van_con_L(string? shipmentType, string expected)
    {
        (await ModalityAsync(shipmentType, Options())).Should().Be(expected, "cuenta la lista de la configuración, no la primera letra");
    }

    [Fact]
    public async Task Sin_lista_configurada_todo_va_con_el_valor_por_omision()
    {
        (await ModalityAsync("LCL", Samples.Options())).Should().Be("F");
    }
}
