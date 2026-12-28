using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// La planta de llenado y el depósito sin dirección elegida se buscan por el id de MDM que envía SIL (<c>mdmReferenceId</c>): el código solo
/// es único dentro de cada empresa. Se prueba desde la foto de SIL hasta el cuerpo de ORT-06.
/// </summary>
public sealed class LugaresPorIdDeMdmTest
{
    private const string Shared = "0000001";

    private static readonly ReferencedLocation Norte = Projected("PLANTA NORTE", "Av. Norte 1, Piura", "200101");
    private static readonly ReferencedLocation Sur = Projected("PLANTA SUR", "Av. Sur 2, Ica", "110101");

    private static ReferencedLocation Projected(string name, string address, string ubigeo) =>
        new(Guid.NewGuid(), Guid.NewGuid(), true, new LocationDetail(Shared, name, address, ubigeo, "0", "0", null));

    private static JsonObject Place(Guid? id, string code = Shared) => new() { ["mdmReferenceId"] = id?.ToString("D"), ["code"] = code, ["name"] = "Nombre en SIL" };

    private static async Task<Result<JsonObject>> BodyAsync(InMemoryCatalog catalog, Action<JsonNode> transport)
    {
        var photo = Unimar.Xms.TestSupport.SilPhoto.Build(new() { OrderId = "ORD-1", Erp = "SIM-ACC-001", Order = Samples.Data() });
        transport(photo["sentOrder"]!["transport"]!);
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

    private static Task<Result<JsonObject>> WithPlantAsync(InMemoryCatalog catalog, JsonObject plant) => BodyAsync(catalog, t => t["fillingPlace"] = plant);

    private static (string Name, string Address, string Ubigeo) Pickup(Result<JsonObject> body, int index)
    {
        var pickup = body.Value["localRecojos"]![index]!;
        return (pickup["localRecojoNombre"]!.GetValue<string>(), pickup["localRecojoDireccion"]!.GetValue<string>(), pickup["localRecojoUbigeo"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dos_empresas_con_el_mismo_codigo_de_planta_llevan_cada_una_su_direccion_en_cualquier_orden_de_llegada(bool reversed)
    {
        var catalog = reversed ? Samples.Catalog().WithProjected(Sur, Norte) : Samples.Catalog().WithProjected(Norte, Sur);

        var norte = await WithPlantAsync(catalog, Place(Norte.ReferenceId));
        var sur = await WithPlantAsync(catalog, Place(Sur.ReferenceId));

        Pickup(norte, 1).Should().Be(("PLANTA NORTE", "Av. Norte 1, Piura", "200101"));
        Pickup(sur, 1).Should().Be(("PLANTA SUR", "Av. Sur 2, Ica", "110101"));
        norte.Value["lugarEntregas"]![0]!["localEntregaDireccion"]!.GetValue<string>().Should().Be("Av. Norte 1, Piura", "es también la entrega del tramo 1");
    }

    [Fact]
    public async Task El_deposito_sin_direccion_elegida_se_busca_por_su_id()
    {
        var catalog = Samples.Catalog().WithProjected(Norte, Sur);

        var body = await BodyAsync(catalog, t =>
        {
            t["emptyContainerDepot"] = Place(Norte.ReferenceId);
            t["emptyContainerDepotAddress"] = null;
        });

        Pickup(body, 0).Should().Be(("PLANTA NORTE", "Av. Norte 1, Piura", "200101"));
    }

    [Fact]
    public async Task Con_la_direccion_elegida_incompleta_el_deposito_se_busca_por_el_id_de_la_direccion()
    {
        var catalog = Samples.Catalog().WithProjected(Norte, Sur);

        var body = await BodyAsync(catalog, t =>
        {
            t["emptyContainerDepot"] = new JsonObject { ["mdmReferenceId"] = Guid.NewGuid().ToString("D"), ["code"] = "RANSA", ["name"] = "RANSA COMERCIAL S.A.C." };
            t["emptyContainerDepotAddress"] = Place(Norte.ReferenceId);
        });

        Pickup(body, 0).Should().Be(("RANSA COMERCIAL S.A.C.", "Av. Norte 1, Piura", "200101"));
    }

    [Fact]
    public async Task Un_id_sin_proyectar_cuyo_codigo_es_de_otra_empresa_se_rechaza_y_no_lleva_su_direccion()
    {
        var result = await WithPlantAsync(Samples.Catalog().WithProjected(Sur), Place(Norte.ReferenceId));

        var error = result.Error.Flatten().Should().ContainSingle().Subject;
        error.Code.Should().Be("ort06.location.missing");
        error.Field.Should().Be("ubicaciones.planta");
        error.Message.Should().Contain(Shared).And.Contain("otro lugar").And.NotContain("Av. Sur");
    }

    [Fact]
    public async Task Sin_id_un_codigo_de_dos_empresas_se_rechaza_en_vez_de_elegir_una()
    {
        var result = await WithPlantAsync(Samples.Catalog().WithProjected(Norte, Sur), Place(null));

        var error = result.Error.Flatten().Should().ContainSingle().Subject;
        error.Code.Should().Be("ort06.location.ambiguous");
        error.Field.Should().Be("ubicaciones.planta");
        error.Message.Should().Contain(Shared).And.Contain("Varias empresas");
    }

    [Fact]
    public async Task Sin_id_un_codigo_de_una_sola_empresa_se_resuelve_como_antes()
    {
        Pickup(await WithPlantAsync(Samples.Catalog().WithProjected(Norte), Place(null)), 1).Name.Should().Be("PLANTA NORTE");
    }

    [Fact]
    public async Task Un_lugar_sembrado_a_mano_se_resuelve_por_su_codigo_aunque_SIL_envie_el_id()
    {
        Pickup(await WithPlantAsync(Samples.Catalog(), Place(Guid.NewGuid(), "PLA-AGRO-01")), 1).Name.Should().Be("PLANTA AGRO SUR");
    }

    [Fact]
    public async Task El_puerto_sigue_por_codigo_aunque_SIL_envie_su_id()
    {
        var photo = Unimar.Xms.TestSupport.SilPhoto.Build(new() { OrderId = "ORD-1", Erp = "SIM-ACC-001", Order = Samples.Data() });
        photo["job"]!["portInstitution"] = Place(Guid.NewGuid(), "TER-APM-01");
        var validated = new Ort06Validator(Samples.Options()).Validate(Samples.Request(photo));

        var homologated = await Samples.Homologator(Samples.Catalog()).HomologateAsync(validated.Value, TestContext.Current.CancellationToken);

        homologated.IsSuccess.Should().BeTrue();
    }
}
