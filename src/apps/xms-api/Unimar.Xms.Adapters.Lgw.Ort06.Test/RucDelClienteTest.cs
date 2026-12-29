using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// El RUC del cliente que envía SIL (F-002): viaja a LOGAWARE sin exigir una fila en la tabla de mapeo. Si hay una fila vigente, por código o
/// por RUC, manda la fila. Se conservan el dígito verificador y la comprobación en CLI-01, y la anulación lleva el mismo documento que el
/// alta. El transportista sigue exigiendo su fila.
/// </summary>
public sealed class RucDelClienteTest
{
    /// <summary>LOGAWARE lo conoce (CLI-01 del simulador) y ninguna fila de mapeo lo tiene.</summary>
    private const string Known = "20104420282";

    /// <summary>RUC válido que LOGAWARE no conoce y ninguna fila de mapeo tiene.</summary>
    private const string Unknown = "20600000005";

    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private static JsonObject Customer(string? code, string? ruc)
    {
        var customer = new JsonObject();
        if (code is not null)
        {
            customer["codigo"] = code;
        }

        if (ruc is not null)
        {
            customer["ruc"] = ruc;
        }

        return customer;
    }

    private static JsonObject Order(string? code, string? ruc) => Samples.Mutate(d => d["cliente"] = Customer(code, ruc));

    private static Task<Result<OrderRequest>> UpsertAsync(string? code, string? ruc, InMemoryCatalog? catalog = null) =>
        Samples.Homologator(catalog ?? Samples.Catalog()).HomologateAsync(Samples.Request(Order(code, ruc)), Cancel);

    private static Task<Result<OrderRequest>> CancelAsync(string? code, string? ruc, InMemoryCatalog? catalog = null) =>
        Samples.Homologator(catalog ?? Samples.Catalog()).HomologateAsync(Samples.Request(Samples.CancelData(code: code, ruc: ruc), OrderAction.Cancel), Cancel);

    private static string DocumentOf(Result<OrderRequest> cancellation) =>
        cancellation.Value.Data!.Value.Deserialize<HomologatedCancellation>(Ort06OrderDataReader.Options)!.CustomerDocument;

    private static string CustomerIn(string? body) => JsonNode.Parse(body!)!["clienteDctoIdentidadNumero"]!.GetValue<string>();

    [Theory]
    [InlineData(null)]
    [InlineData("CLI-NUEVO")]
    public async Task Sin_fila_viaja_el_RUC_de_SIL_y_es_la_llave_de_los_rechazos(string? code)
    {
        var order = HomologatedOrderReader.Read((await UpsertAsync(code, Known)).Value)!;

        order.CustomerRuc.Should().Be(Known);
        order.CustomerKey.Should().Be(new PartyKey(PartyKeyType.TaxId, Known));
    }

    [Theory]
    [InlineData("CLI-000245", "20512345678", "la fila por código")]
    [InlineData(null, "20601234565", "la fila por RUC, sin código")]
    [InlineData("CLI-NUEVO", "20601234565", "la fila por RUC, con un código que no tiene fila")]
    public async Task Con_fila_vigente_por_codigo_o_por_RUC_manda_la_fila_en_el_alta_y_en_la_anulacion(string? code, string ruc, string because)
    {
        HomologatedOrderReader.Read((await UpsertAsync(code, ruc)).Value)!.CustomerRuc.Should().Be("20512345671", because);
        DocumentOf(await CancelAsync(code, ruc)).Should().Be("20512345671", because);
    }

    [Fact]
    public async Task Si_hay_una_fila_por_codigo_y_otra_por_RUC_manda_la_del_codigo()
    {
        var order = HomologatedOrderReader.Read((await UpsertAsync("CLI-0001", "20601234565")).Value)!;

        order.CustomerRuc.Should().Be("20100412447");
        order.CustomerKey.Should().Be(new PartyKey(PartyKeyType.SilCode, "CLI-0001"));
    }

    [Theory]
    [InlineData("CLI-BAJA")]
    [InlineData(null)]
    public async Task Una_fila_dada_de_baja_no_cuenta_y_viaja_el_RUC_de_SIL(string? code)
    {
        var catalog = Samples.Catalog().WithParty(PartyKind.Customer, new PartyMapping(null, Known, "20512345671", "CLIENTE DADO DE BAJA"), active: false);

        HomologatedOrderReader.Read((await UpsertAsync(code, Known, catalog)).Value)!.CustomerRuc.Should().Be(Known);
        DocumentOf(await CancelAsync(code, Known, catalog)).Should().Be(Known);
    }

    [Theory]
    [InlineData("20104420283")]
    [InlineData("2010442028")]
    [InlineData(" 20104420282")]
    public async Task Un_RUC_de_SIL_invalido_se_rechaza_y_pide_corregirlo_en_SIL_y_no_el_mapeo(string ruc)
    {
        foreach (var result in new[] { await UpsertAsync("CLI-NUEVO", ruc), await CancelAsync("CLI-NUEVO", ruc) })
        {
            result.Error.Code.Should().Be("ort06.customer.ruc.invalid");
            result.Error.Field.Should().Be("cliente");
            result.Error.Message.Should().Contain($"«{ruc}»").And.Contain("SIL").And.NotContain("mapeo");
        }
    }

    [Fact]
    public async Task Un_cliente_con_codigo_sin_fila_y_sin_RUC_se_rechaza_y_dice_lo_que_falta()
    {
        foreach (var result in new[] { await UpsertAsync("CLI-EXTRANJERO", null), await CancelAsync("CLI-EXTRANJERO", null) })
        {
            result.Error.Code.Should().Be("ort06.homologation.missing");
            result.Error.Field.Should().Be("cliente");
            result.Error.Message.Should().Contain("«CLI-EXTRANJERO»").And.Contain("PE-RUC").And.Contain("mapeo vigente");
        }
    }

    [Fact]
    public async Task Un_transportista_sin_fila_se_rechaza_aunque_traiga_un_RUC_valido()
    {
        var data = Samples.Mutate(d =>
        {
            d["cliente"] = Customer(null, Known);
            d["transportista"] = Customer(null, "20609452693");
        });

        var result = await Samples.Homologator(Samples.Catalog()).HomologateAsync(Samples.Request(data), Cancel);

        result.Error.Code.Should().Be("ort06.homologation.missing");
        result.Error.Flatten().Should().ContainSingle("el cliente sin fila ya no falta").Which.Field.Should().Be("transportista");
    }

    [Fact]
    public async Task Un_cliente_sin_fila_que_existe_en_LOGAWARE_se_acepta_y_su_anulacion_lleva_el_mismo_documento()
    {
        await using var harness = await Harness.StartAsync();

        (await harness.RunAsync(Samples.Sent(Order(null, Known)))).Should().BeOfType<OrderAccepted>();
        CustomerIn(harness.Simulator.State.LastBodyOf("SIM-ACC-001")).Should().Be(Known);

        (await harness.RunAsync(Samples.Sent(new JsonObject { ["cliente"] = Customer(null, Known) }, OrderAction.Cancel))).Should().BeOfType<OrderAccepted>();
        var cancellation = harness.Simulator.State.LastBodyOf("SIM-ACC-001");
        JsonNode.Parse(cancellation!)!["evento"]!.GetValue<string>().Should().Be("C");
        CustomerIn(cancellation).Should().Be(Known);
    }

    [Fact]
    public async Task Un_cliente_sin_fila_que_no_existe_en_LOGAWARE_se_rechaza_por_CLI_01_y_pide_su_alta()
    {
        await using var harness = await Harness.StartAsync();

        var rejected = (await harness.RunAsync(Samples.Sent(Order(null, Unknown)))).Should().BeOfType<OrderRejected>().Subject;

        rejected.Code.Should().Be("ort06.customer.not_found");
        rejected.Origin.Should().Be(RejectionOrigin.Provider);
        rejected.Reason.Should().Contain($"RUC de SIL «{Unknown}»").And.Contain("dar de alta al cliente en LOGAWARE");
        harness.Simulator.State.Orders.Should().BeEmpty("no sale ninguna llamada a ORT-06");
    }

    [Theory]
    [InlineData(OrderAction.Upsert, "CLI-EXTRANJERO", "ort06.homologation.missing")]
    [InlineData(OrderAction.Cancel, "CLI-EXTRANJERO", "ort06.homologation.missing")]
    [InlineData(OrderAction.Upsert, null, "ort06.field.required")]
    [InlineData(OrderAction.Cancel, null, "ort06.field.required")]
    public async Task Un_cliente_extranjero_sin_PE_RUC_se_rechaza_sin_llamar_y_dice_que_falta_el_RUC(OrderAction action, string? code, string error)
    {
        await using var harness = await Harness.StartAsync();
        var request = Samples.Sent(Order(code, Known), action);
        var photo = JsonNode.Parse(request.Data!.Value.GetRawText())!.AsObject();
        photo["job"]!["customer"]!["taxIdentifier"] = new JsonObject { ["type"] = "US-EIN", ["number"] = "123456789", ["countryCode"] = "US" };

        var rejected = (await harness.RunAsync(request with { Data = JsonDocument.Parse(photo.ToJsonString()).RootElement })).Should().BeOfType<OrderRejected>().Subject;

        rejected.Code.Should().Be(error);
        rejected.Reason.Should().Contain("RUC").And.Contain("identificador tributario").And.Contain("PE-RUC");
        harness.Simulator.State.Logins.Should().Be(0);
    }
}
