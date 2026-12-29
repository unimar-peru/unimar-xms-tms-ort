using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// El recojo del tramo 1 lleva el nombre del depósito de vacíos (F-053 y F-075), no el de la dirección elegida, que puede repetirse entre
/// empresas; la dirección y el UBIGEO sí son los de la dirección elegida. Se prueba desde la foto de SIL hasta el cuerpo de ORT-06.
/// </summary>
public sealed class DepositoDeVaciosTest
{
    private static async Task<Result<JsonObject>> BodyAsync(string? depotName, bool withAddress = true)
    {
        var photo = Unimar.Xms.TestSupport.SilPhoto.Build(new() { OrderId = "ORD-1", Erp = "SIM-ACC-001", Order = Samples.Data() });
        var transport = photo["sentOrder"]!["transport"]!;
        transport["emptyContainerDepot"] = new JsonObject { ["code"] = withAddress ? "RANSA" : "DEP-CALLAO-01", ["name"] = depotName };
        if (!withAddress)
        {
            transport["emptyContainerDepotAddress"] = null;
        }

        var validated = new Ort06Validator(Samples.Options()).Validate(Samples.Request(photo));
        if (validated.IsFailure)
        {
            return Result<JsonObject>.Failure(validated.Error);
        }

        var homologated = await Samples.Homologator(Samples.Catalog()).HomologateAsync(validated.Value, TestContext.Current.CancellationToken);
        return homologated.IsFailure
            ? Result<JsonObject>.Failure(homologated.Error)
            : Result<JsonObject>.Success(JsonNode.Parse(Ort06Translator.Default.Translate(homologated.Value).Value.Body)!.AsObject());
    }

    private static string Text(JsonNode? node, string field) => node![field]!.GetValue<string>();

    [Fact]
    public async Task Con_direccion_elegida_el_recojo_lleva_el_nombre_del_deposito_y_la_direccion_y_el_UBIGEO_elegidos()
    {
        var body = (await BodyAsync(" RANSA COMERCIAL S.A.C. ")).Value;

        var pickup = body["localRecojos"]![0];
        Text(pickup, "localRecojoNombre").Should().Be("RANSA COMERCIAL S.A.C.");
        Text(pickup, "localRecojoDireccion").Should().Be("Av. Prueba 100, Callao");
        Text(pickup, "localRecojoUbigeo").Should().Be("070101");
        Text(body["planes"]![0], "localRecojoNombre").Should().Be("RANSA COMERCIAL S.A.C.", "el tramo 1 y localRecojos deben coincidir");
    }

    [Fact]
    public async Task El_lugar_de_llenado_y_el_puerto_no_cambian()
    {
        var body = (await BodyAsync("RANSA COMERCIAL S.A.C.")).Value;

        Text(body["localRecojos"]![1], "localRecojoNombre").Should().Be("PLANTA AGRO SUR");
        body["lugarEntregas"]!.AsArray().Select(d => Text(d, "localEntregaNombre")).Should().Equal("PLANTA AGRO SUR", "TERMINAL APM CALLAO");
        Text(body["planes"]![1], "localRecojoNombre").Should().Be("PLANTA AGRO SUR");
    }

    [Fact]
    public async Task Sin_direccion_elegida_viaja_el_nombre_de_la_proyeccion_de_MDM_como_antes()
    {
        var body = (await BodyAsync("NOMBRE EN SIL", withAddress: false)).Value;

        Text(body["localRecojos"]![0], "localRecojoNombre").Should().Be("DEPOSITO TEMPORAL CALLAO");
    }

    [Fact]
    public async Task Un_nombre_de_60_caracteres_viaja_entero_y_uno_de_61_se_rechaza_sin_recortarlo()
    {
        var fits = (await BodyAsync(new string('R', 60))).Value;
        var tooLong = await BodyAsync(new string('R', 61));

        Text(fits["localRecojos"]![0], "localRecojoNombre").Should().Be(new string('R', 60));
        tooLong.Error.Flatten().Should().ContainSingle(e => e.Code == "ort06.field.length" && e.Field == "ubicaciones.depositoTemporalNombre")
            .Which.Message.Should().Contain("60 caracteres");
    }
}
