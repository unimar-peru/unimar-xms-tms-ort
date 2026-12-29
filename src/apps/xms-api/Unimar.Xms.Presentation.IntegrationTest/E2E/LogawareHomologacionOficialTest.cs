using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Infrastructure.Persistence.Entities;

namespace Unimar.Xms.Presentation.IntegrationTest.E2E;

/// <summary>
/// Una base recién migrada con la homologación oficial y nada más: lo que habrá en QA, UAT y PRODUCCIÓN. Una exportación por Paita se rechaza solo por el
/// terminal, que MDM no publica (G-052), y con su fila llega a LOGAWARE. Sin Docker, la prueba se salta con el motivo.
/// </summary>
[Collection(LogawareOfficialSeedBrokerCollection.Name)]
public sealed class LogawareHomologacionOficialTest(LogawareOfficialSeedBrokerEnvironment broker)
{
    private const string Terminal = "PEPAI-TERMINALES-POR";
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("PAITA")]
    [InlineData("PIURA")]
    public async Task Una_exportacion_por_Paita_solo_necesita_la_carga_oficial_y_la_fila_de_su_terminal(string site)
    {
        Assert.SkipUnless(broker.IsAvailable, broker.UnavailableReason);
        await RemoveTerminalAsync();
        var plant = await PlantFromMdmAsync();
        var (order, erp) = (LogawareSeeds.NewOrderId(), LogawareSeeds.Erp("ACC"));

        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, new LogawareSeeds.OrderVersion(1, ThroughPaita(site, plant))));

        var rejected = (await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 1)).Single();
        Header(rejected, "ce_type").Should().Be(TmsOrderAcknowledgementContract.RejectedType);
        Encoding.UTF8.GetString(rejected.Message.Value).Should().Contain("ort06.location.missing").And.Contain(Terminal)
            .And.NotContain("ort06.homologation.missing", "unidad, tipo de servicio y centro de costo salen de la carga oficial");
        broker.Simulator.State.CallsOf(erp).Should().Be(0);

        await AddTerminalAsync();
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, new LogawareSeeds.OrderVersion(2, ThroughPaita(site, plant))));

        var acknowledgements = await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 2);
        Header(acknowledgements[1], "ce_type").Should().Be(TmsOrderAcknowledgementContract.AcceptedType);
        var body = broker.Simulator.State.LastBodyOf(erp)!;
        body.Should().Contain("\"OPE\"").And.Contain("\"CNT\"").And.Contain("\"EXPO\"").And.Contain("{\"dato01\":\"046\",\"dato02\":\"40\"}", "la aduana de Paita");
        body.Should().Contain("PALTA-HASS", "el producto viaja como en SIL, sin fila");
    }

    private static System.Text.Json.Nodes.JsonObject ThroughPaita(string site, Guid plant) => LogawareSeeds.Data(d =>
    {
        d["centroCosto"] = site;
        d["unidad"] = "CONTAINER";
        d["maritimo"]!["pol"] = "PEPAI";
        var places = d["ubicaciones"]!;
        places["terminal"] = Terminal;
        places["planta"] = "0000001";
        places["plantaId"] = plant.ToString("D");
        // Como lo envía SIL: el depósito va con el nombre y la dirección elegida en la propia orden.
        places["depositoTemporal"] = "0002";
        places["depositoTemporalNombre"] = "DEPOSITO DE PRUEBA";
        places["depositoTemporalDireccion"] = "Calle de prueba 2";
        places["depositoTemporalUbigeo"] = "200501";
    });

    private async Task<Guid> PlantFromMdmAsync()
    {
        var (id, plant) = (Guid.NewGuid(), Guid.NewGuid());
        await broker.PublishAsync(MdmPartyStateContract.Topic, new SilEvent(MdmPartyStateContract.EventType, id.ToString("D"), $$"""
            {
              "mdmReferenceId": "{{id}}", "sequence": 1, "code": "CLIENTE-PRUEBA", "name": "CLIENTE DE PRUEBA S.A.C.", "status": "Active", "roles": [],
              "establishments": [
                { "mdmReferenceId": "{{Guid.NewGuid()}}", "code": "0000", "name": "Principal", "isPrincipal": true, "isActive": true, "isClosed": false,
                  "address": { "line1": "Calle de prueba 1", "district": "Piura", "ubigeo": "200101" },
                  "fillingSites": [ { "mdmReferenceId": "{{plant}}", "code": "0000001", "name": "PLANTA DE PRUEBA", "status": "Active", "validFrom": "2024-01-01", "validTo": null } ] }
              ]
            }
            """));
        await using var db = broker.CreateContext();
        var deadline = DateTime.UtcNow + BrokerEnvironment.Patience;
        while (!await db.MdmLocations.AnyAsync(l => l.MdmReferenceId == plant, Cancel))
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "el lugar de llenado llega de MDM");
            await Task.Delay(200, Cancel);
        }

        return plant;
    }

    private async Task RemoveTerminalAsync()
    {
        await using var db = broker.CreateContext();
        await db.Locations.Where(l => l.PlaceCode == Terminal).ExecuteDeleteAsync(Cancel);
    }

    private async Task AddTerminalAsync()
    {
        await using var db = broker.CreateContext();
        db.Locations.Add(new LocationEntry
        {
            PlaceCode = Terminal, Name = "TERMINAL DE PRUEBA", Address = "Calle de prueba 3", Ubigeo = "200501", Latitude = "0", Longitude = "0", Active = true, UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(Cancel);
    }

    private static string Header(ConsumeResult<string, byte[]> record, string name) => Encoding.UTF8.GetString(record.Message.Headers.GetLastBytes(name));
}
