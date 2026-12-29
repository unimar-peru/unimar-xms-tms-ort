using System.Text.Json;
using FluentAssertions;
using Unimar.Xms.Application.Homologation;

namespace Unimar.Xms.Infrastructure.Test.Homologation;

/// <summary>
/// D-011 y RV-SUITE-001 RS-13 de <c>unimar-scm</c>: de un estado de Party de MDM a los lugares que una orden ORT-06 puede nombrar. Antes nada
/// alimentaba la proyección y un depósito nuevo de MDM se rechazaba con <c>ort06.location.missing</c>.
/// </summary>
public sealed class MdmPartyLocationsTest
{
    private static readonly DateOnly Today = new(2026, 12, 6);

    /// <summary>El estado de DEPOSITO-SANTA-ROSA tal como lo publica MDM en <c>mdm.party.state</c> (recortado a lo que XMS lee).</summary>
    private const string SantaRosa = """
        {
          "mdmReferenceId": "a0000000-0000-4000-8000-000000000001", "code": "DEPOSITO-SANTA-ROSA", "name": "DEPÓSITO TEMPORAL SANTA ROSA S.A.C.", "status": "Active",
          "roles": [ { "roleTypeCode": "WAREHOUSE_KEEPER", "status": "Active", "validFrom": "2024-03-01", "validTo": null } ],
          "establishments": [
            { "mdmReferenceId": "a0000000-0000-4000-8000-000000000002", "code": "CARABAYLLO", "name": "Depósito Carabayllo", "isPrincipal": true, "isActive": true, "isClosed": false,
              "address": { "line1": "Av. Universitaria Norte km 22", "district": "Carabayllo", "ubigeo": "150106" }, "fillingSites": [] },
            { "mdmReferenceId": "a0000000-0000-4000-8000-000000000003", "code": "VENTANILLA", "name": "Depósito Ventanilla", "isPrincipal": false, "isActive": true, "isClosed": false,
              "address": { "line1": "Av. Pedro Beltrán km 5", "district": "Ventanilla", "ubigeo": "070106" }, "fillingSites": [] }
          ]
        }
        """;

    private static MdmPartyState Read(string json) => JsonSerializer.Deserialize<MdmPartyState>(json, JsonSerializerOptions.Web)!;

    [Fact]
    public void Un_deposito_se_proyecta_por_su_codigo_y_por_el_de_cada_establecimiento_con_direccion_y_ubigeo()
    {
        var locations = MdmPartyLocations.From(Read(SantaRosa), Today);

        locations.Select(l => l.Code).Should().BeEquivalentTo("DEPOSITO-SANTA-ROSA", "CARABAYLLO", "VENTANILLA");
        var party = locations.Single(l => l.Code == "DEPOSITO-SANTA-ROSA");
        party.Address.Should().Be("Av. Universitaria Norte km 22, Carabayllo", "sin dirección elegida, la del establecimiento principal");
        party.Ubigeo.Should().Be("150106");
        party.Active.Should().BeTrue();
        var ventanilla = locations.Single(l => l.Code == "VENTANILLA");
        ventanilla.Name.Should().Be("Depósito Ventanilla");
        ventanilla.Address.Should().Be("Av. Pedro Beltrán km 5, Ventanilla");
        ventanilla.Ubigeo.Should().Be("070106");
        ventanilla.Latitude.Should().Be("0", "los establecimientos no traen coordenadas");
    }

    [Fact]
    public void Cada_lugar_lleva_su_id_de_MDM_y_el_de_su_empresa_tambien_si_dos_repiten_el_codigo()
    {
        var party = Read(SantaRosa);
        var site = new MdmFillingSite { MdmReferenceId = Guid.Parse("a0000000-0000-4000-8000-000000000004"), Code = "CARABAYLLO", Name = "Patio", Status = "Active" };
        var repeated = party with { Establishments = [party.Establishments![0] with { FillingSites = [site] }] };

        var locations = MdmPartyLocations.From(repeated, Today);

        locations.Select(l => (l.Code, l.ReferenceId)).Should().Equal(
            [("DEPOSITO-SANTA-ROSA", party.MdmReferenceId), ("CARABAYLLO", party.Establishments[0].MdmReferenceId), ("CARABAYLLO", site.MdmReferenceId)],
            "el lugar de llenado va el último: es el que queda en la tabla por código");
        locations.Should().OnlyContain(l => l.OwnerId == party.MdmReferenceId && l.OwnerId != null);
    }

    [Fact]
    public void Los_establecimientos_de_una_Party_que_no_es_deposito_no_se_proyectan_por_su_codigo()
    {
        var customer = Read(SantaRosa.Replace("WAREHOUSE_KEEPER", "CUSTOMER", StringComparison.Ordinal));

        MdmPartyLocations.From(customer, Today).Select(l => l.Code).Should().Equal("DEPOSITO-SANTA-ROSA");
    }

    [Fact]
    public void Un_lugar_de_llenado_se_proyecta_con_la_direccion_de_su_establecimiento_y_sus_coordenadas()
    {
        const string mango = """
            {
              "code": "MANGO-SULLANA", "name": "MANGOS SULLANA S.A.C.", "status": "Active", "roles": [],
              "establishments": [
                { "code": "SULLANA", "name": "Oficina principal Sullana", "isPrincipal": true, "isActive": true, "isClosed": false,
                  "address": { "line1": "Av. Buenos Aires 410", "district": "Sullana", "ubigeo": "200601" },
                  "fillingSites": [
                    { "code": "PLANTA-CALLAO", "name": "Planta de empaque Callao", "status": "Active", "validFrom": "2026-12-05", "validTo": null,
                      "location": { "latitude": -12.0464, "longitude": -77.1228 } },
                    { "code": "PLANTA-VIEJA", "name": "Planta vieja", "status": "Active", "validFrom": "2024-01-01", "validTo": "2026-06-30" }
                  ] }
              ]
            }
            """;

        var locations = MdmPartyLocations.From(Read(mango), Today);

        var plant = locations.Single(l => l.Code == "PLANTA-CALLAO");
        plant.Address.Should().Be("Av. Buenos Aires 410, Sullana");
        plant.Ubigeo.Should().Be("200601");
        plant.Latitude.Should().Be("-12.0464");
        plant.Longitude.Should().Be("-77.1228");
        plant.Active.Should().BeTrue();
        locations.Single(l => l.Code == "PLANTA-VIEJA").Active.Should().BeFalse("su vigencia terminó");
    }

    [Fact]
    public void Una_Party_inactiva_o_un_establecimiento_cerrado_dejan_sus_lugares_no_vigentes()
    {
        var inactive = Read(SantaRosa) with { Status = "Inactive" };
        MdmPartyLocations.From(inactive, Today).Should().HaveCount(3).And.OnlyContain(l => !l.Active);

        var party = Read(SantaRosa);
        var closed = party with { Establishments = [party.Establishments![0], party.Establishments[1] with { IsClosed = true }] };
        var locations = MdmPartyLocations.From(closed, Today);
        locations.Single(l => l.Code == "VENTANILLA").Active.Should().BeFalse();
        locations.Single(l => l.Code == "CARABAYLLO").Active.Should().BeTrue();
    }

    [Fact]
    public void Nombre_y_direccion_se_recortan_al_tope_de_ORT_06_y_una_Party_sin_codigo_no_proyecta_nada()
    {
        var longName = Read(SantaRosa.Replace("Depósito Ventanilla", new string('V', 80), StringComparison.Ordinal));
        MdmPartyLocations.From(longName, Today).Single(l => l.Code == "VENTANILLA").Name.Should().HaveLength(MdmPartyLocations.NameMaxLength);

        MdmPartyLocations.From(new MdmPartyState { Code = " " }, Today).Should().BeEmpty();
    }
}
