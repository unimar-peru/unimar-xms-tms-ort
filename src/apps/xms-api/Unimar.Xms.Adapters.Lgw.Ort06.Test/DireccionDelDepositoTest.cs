using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// Con dirección elegida, la dirección y el UBIGEO del depósito de vacíos salen de la foto de SIL y no de la proyección. Aquí la proyección es una
/// fila sin id de MDM: por su código viajaría la dirección de otra empresa. Se prueba desde la foto de SIL hasta el
/// cuerpo de ORT-06.
/// </summary>
public sealed class DireccionDelDepositoTest
{
    private const string Shared = "PRINCIPAL";

    private static JsonObject Address(string? line, string? ubigeo, string? district = "Callao") => new()
    {
        ["code"] = Shared,
        ["name"] = "PLANTA PRINCIPAL",
        ["addressLine1"] = line,
        ["addressLine2"] = "Almacén 3",
        ["reference"] = "Portón 2",
        ["ubigeo"] = ubigeo,
        ["department"] = "Callao",
        ["province"] = "Callao",
        ["district"] = district,
    };

    // El catálogo solo guarda una fila por código: la de la última empresa que lo usó.
    private static InMemoryCatalog WithOtherCompany() =>
        Samples.Catalog().WithPlace(new LocationDetail(Shared, "PLANTA PRINCIPAL", "Av. De Otra Empresa 1, Paita", "200501", "0", "0", null));

    private static async Task<Result<JsonObject>> BodyAsync(InMemoryCatalog catalog, JsonObject? address, string depot = "RANSA COMERCIAL S.A.C.")
    {
        var photo = Unimar.Xms.TestSupport.SilPhoto.Build(new() { OrderId = "ORD-1", Erp = "SIM-ACC-001", Order = Samples.Data() });
        var transport = photo["sentOrder"]!["transport"]!;
        transport["emptyContainerDepot"] = new JsonObject { ["code"] = "DEP-CALLAO-01", ["name"] = depot };
        transport["emptyContainerDepotAddress"] = address;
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

    private static (string Name, string Address, string Ubigeo) Pickup(Result<JsonObject> body)
    {
        var pickup = body.Value["localRecojos"]![0]!;
        return (pickup["localRecojoNombre"]!.GetValue<string>(), pickup["localRecojoDireccion"]!.GetValue<string>(), pickup["localRecojoUbigeo"]!.GetValue<string>());
    }

    [Fact]
    public async Task Dos_empresas_con_el_mismo_codigo_de_direccion_llevan_cada_una_la_suya()
    {
        var catalog = WithOtherCompany();

        var ransa = await BodyAsync(catalog, Address("Av. Argentina Nro. 2085", "070101"));
        var neptunia = await BodyAsync(catalog, Address("Av. Gambetta km 5", "070106", "Ventanilla"), "NEPTUNIA S.A.");

        Pickup(ransa).Should().Be(("RANSA COMERCIAL S.A.C.", "Av. Argentina Nro. 2085, Callao", "070101"));
        Pickup(neptunia).Should().Be(("NEPTUNIA S.A.", "Av. Gambetta km 5, Ventanilla", "070106"));
    }

    [Theory]
    [InlineData(" Av. Argentina Nro. 2085 ", " Callao ")]
    [InlineData("Av. Argentina Nro. 2085", null)]
    [InlineData("Av. Argentina Nro. 2085", " ")]
    public async Task La_direccion_se_escribe_igual_que_en_la_proyeccion_de_MDM(string line, string? district)
    {
        var party = new MdmPartyState
        {
            Code = "RANSA", Name = "RANSA COMERCIAL S.A.C.", Status = "Active",
            Establishments = [new MdmEstablishment { Code = Shared, IsPrincipal = true, IsActive = true, Address = new MdmAddress { Line1 = line, District = district, Ubigeo = "070101" } }],
        };
        var projected = MdmPartyLocations.From(party, new DateOnly(2026, 12, 23)).Single();

        var body = await BodyAsync(WithOtherCompany(), Address(line, "070101", district));

        Pickup(body).Should().Be(("RANSA COMERCIAL S.A.C.", projected.Address, projected.Ubigeo), "una diferencia de escritura crea otro local en LOGAWARE");
    }

    [Fact]
    public async Task Con_la_foto_completa_un_deposito_sin_proyectar_no_rechaza_la_orden()
    {
        var body = await BodyAsync(Samples.Catalog(), Address("Av. Argentina Nro. 2085", "070101"));

        Pickup(body).Address.Should().Be("Av. Argentina Nro. 2085, Callao");
    }

    [Theory]
    [InlineData(null, "070101")]
    [InlineData(" ", "070101")]
    [InlineData("Av. Argentina Nro. 2085", null)]
    [InlineData("Av. Argentina Nro. 2085", " ")]
    public async Task Sin_linea_de_direccion_o_sin_UBIGEO_en_la_foto_se_usa_la_proyeccion_entera(string? line, string? ubigeo)
    {
        var projected = await BodyAsync(WithOtherCompany(), Address(line, ubigeo));
        var missing = await BodyAsync(Samples.Catalog(), Address(line, ubigeo));

        Pickup(projected).Should().Be(("RANSA COMERCIAL S.A.C.", "Av. De Otra Empresa 1, Paita", "200501"), "no se mezclan la dirección de una fuente y el UBIGEO de otra");
        missing.Error.Code.Should().Be("ort06.location.missing");
    }

    [Fact]
    public async Task Una_direccion_de_200_caracteres_viaja_entera_y_una_de_201_se_rechaza_sin_recortarla()
    {
        var fits = await BodyAsync(Samples.Catalog(), Address(new string('A', 192), "070101"));
        var tooLong = await BodyAsync(Samples.Catalog(), Address(new string('A', 193), "070101"));

        Pickup(fits).Address.Should().HaveLength(200).And.EndWith(", Callao");
        tooLong.Error.Flatten().Should().ContainSingle(e => e.Code == "ort06.field.length" && e.Field == "ubicaciones.depositoTemporalDireccion")
            .Which.Message.Should().Contain("200 caracteres");
    }

    [Fact]
    public async Task Sin_direccion_elegida_todo_sale_de_la_proyeccion_como_antes()
    {
        var body = await BodyAsync(Samples.Catalog(), address: null);

        Pickup(body).Should().Be(("DEPOSITO TEMPORAL CALLAO", "Av. Prueba 100, Callao", "070101"));
    }
}
