using Unimar.Xms.TestSupport;
using Unimar.Xms.Presentation.Endpoints.Tms;
using System.Net.Http.Json;
using System.Net;
using System.Diagnostics.Metrics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Confluent.Kafka;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Serilog.Events;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Presentation.IntegrationTest.E2E;

/// <summary>
/// <c>LGW-ORT-06</c> de extremo a extremo con Kafka y SQL Server REALES, el host completo y el simulador de LOGAWARE (D-005): cada
/// criterio de aceptación de PRD-XMS-001 que depende del tercero, con el estado que el simulador deja. Sin Docker, cada prueba se
/// salta con el motivo. «100 % contra simulador, cierre condicional»: lo que el simulador no puede probar (el Swagger real) no está aquí.
/// </summary>
[Collection(LogawareBrokerCollection.Name)]
public sealed class LogawareDeExtremoAExtremoTest(LogawareBrokerEnvironment broker)
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private void Require() => Assert.SkipUnless(broker.IsAvailable, broker.UnavailableReason);

    private static string Header(ConsumeResult<string, byte[]> record, string name) =>
        Encoding.UTF8.GetString(record.Message.Headers.GetLastBytes(name));

    private static JsonElement Body(ConsumeResult<string, byte[]> record) => JsonDocument.Parse(record.Message.Value).RootElement;

    private async Task<OrderCorrelation> CorrelationAsync(string order)
    {
        await using var db = broker.CreateContext();
        var id = OrderId.Create(order).Value;
        return await db.Correlations.AsNoTracking().SingleAsync(c => c.OrderId == id, Cancel);
    }

    private async Task<ConsumeResult<string, byte[]>> ResultAsync(string order)
    {
        var results = await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 1);
        return results.Should().ContainSingle($"la orden {order} termina en un resultado").Subject;
    }

    /// <summary>Publica un testigo al final y espera su acuse: todo lo anterior de la partición ya se procesó.</summary>
    private async Task DrainAsync()
    {
        var sentinel = LogawareSeeds.NewOrderId();
        await broker.PublishAsync(LogawareSeeds.Issued(sentinel, LogawareSeeds.Erp("ACC"), 1));
        (await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, sentinel, 1)).Should().HaveCount(1, "el testigo cierra la tanda");
    }

    [Fact]
    public async Task Una_orden_de_SIL_llega_por_el_bus_se_envia_a_LOGAWARE_y_el_acuse_vuelve_con_el_numero_de_ORT_el_erpCodigo_y_el_localizador()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1) with { TransactionId = "TX-2026-E2EE2E01" });

        var ack = await ResultAsync(order);

        Header(ack, "ce_type").Should().Be(TmsOrderAcknowledgementContract.AcceptedType);
        Header(ack, "unimar.adapter.code").Should().Be("LGW-ORT-06");
        Header(ack, "unimar.adapter.family").Should().Be("LGW-ORT");
        Header(ack, "unimar.adapter.system").Should().Be("LGW");
        Header(ack, "unimar.transaction.id").Should().Be("TX-2026-E2EE2E01", "CA-XMS-023: se adopta y se devuelve");
        var simulated = broker.Simulator.State.Find(erp)!;
        var body = Body(ack);
        body.GetProperty("externalReference").GetString().Should().Be(simulated.Number, "CA-XMS-015");
        body.GetProperty("serviceOrderCode").GetString().Should().Be(erp);
        body.GetProperty("result").GetString().Should().Be("ACCEPTED");
        body.GetProperty("targetSystem").GetProperty("code").GetString().Should().Be("LOGAWARE_TMS");
        simulated.Submissions.Should().Be(1, "CA-XMS-008: una sola orden en LOGAWARE");
        broker.Simulator.State.LastBodyOf(erp).Should().NotContain("TX-2026-", "CA-XMS-025: el sistema externo no recibe el identificador de transacción");
        JsonDocument.Parse(broker.Simulator.State.LastBodyOf(erp)!).RootElement.GetProperty("datosAdicionales").EnumerateObject().Select(d => d.Name)
            .Should().Equal(Enumerable.Range(1, 17).Select(position => $"dato{position:00}"), "los 17 registrados en el TMS, haya o no dato");
        broker.Simulator.State.LastBodyOf(erp).Should().Contain("\"dato01\":\"118\",\"dato02\":\"40\"", "embarca por PECLL y es EXPO, con los mapas del archivo del host");
        broker.Simulator.State.LastBodyOf(erp).Should().Contain($"\"contactoMail\":\"{SilPhoto.SenderEmail}\"", "viaja el correo de quien transfirió la orden en SIL");
        await using (var db = broker.CreateContext())
        {
            var erpCodigo = ErpCodigo.Create(erp).Value;
            (await db.Dispatches.AsNoTracking().SingleAsync(d => d.ErpCodigo == erpCodigo, Cancel)).Photo.Should().NotContain(SilPhoto.SenderEmail, "es un dato personal; la anulación trae el de quien anula");
        }

        var row = await CorrelationAsync(order);
        row.Status.Should().Be(CorrelationStatus.Accepted);
        row.OrtNumber.Should().Be(simulated.Number);
        row.ErpCodigo!.Value.Should().Be(erp);
        row.TransactionId.Value.Should().Be("TX-2026-E2EE2E01", "CA-XMS-021");
        row.Adapter.ToString().Should().Be("LGW-ORT-06");
    }

    [Fact]
    public async Task Mientras_LOGAWARE_recibe_la_orden_XMS_no_retiene_ninguna_transaccion_de_base_de_datos_abierta()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1));

        await ResultAsync(order);

        broker.OpenTransactionsWhenCalled(erp).Should().Be(0, "D-027: la llamada HTTP no corre con la transacción del inbox abierta");
    }

    [Fact]
    public async Task Una_orden_en_curso_huerfana_por_una_caida_se_retoma_con_la_reentrega_sin_duplicar_en_LOGAWARE_ni_en_el_resultado()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        // Lo que deja una caída entre la reserva y el registro: la correlación «en curso» sin resultado y la orden ya en LOGAWARE.
        var receipt = new OrderReceipt(
            AdapterCode.Parse("LGW-ORT-06"), OrderId.Create(order).Value, OrderVersion.Create(1).Value, TransactionId.Create("TX-2026-HFRFN001").Value, ErpCodigo.Create(erp).Value);
        await using (var db = broker.CreateContext())
        {
            db.Correlations.Add(OrderCorrelation.Open(receipt, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync(Cancel);
        }

        var already = broker.Simulator.State.Upsert(erp);
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1) with { TransactionId = "TX-2026-HFRFN001" });

        var ack = await ResultAsync(order);
        await DrainAsync();

        Header(ack, "ce_type").Should().Be(TmsOrderAcknowledgementContract.AcceptedType);
        Body(ack).GetProperty("externalReference").GetString().Should().Be(already.Number, "D-027: la misma orden de LOGAWARE");
        broker.Simulator.State.Orders.Count(o => o.ErpCodigo == erp).Should().Be(1, "el upsert por erpCodigo no crea otra orden");
        broker.ReadUntilEnd(TmsOrderAcknowledgementContract.Topic, order).Should().HaveCount(1, "un solo resultado publicado");
        (await CorrelationAsync(order)).Status.Should().Be(CorrelationStatus.Accepted);
    }

    [Fact]
    public async Task El_nombre_y_la_direccion_de_cada_lugar_llegan_a_LOGAWARE_exactamente_iguales_a_las_semillas_en_cada_envio()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1));
        await ResultAsync(order);
        var first = JsonDocument.Parse(broker.Simulator.State.LastBodyOf(erp)!).RootElement;

        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 2));
        await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 2);
        var second = JsonDocument.Parse(broker.Simulator.State.LastBodyOf(erp)!).RootElement;

        first.GetProperty("localRecojos")[1].GetProperty("localRecojoNombre").GetString().Should().Be("PLANTA AGRO SUR");
        first.GetProperty("localRecojos")[1].GetProperty("localRecojoDireccion").GetString().Should().Be("Km 12 Panamericana Sur, Lurín");
        first.GetProperty("lugarEntregas")[1].GetProperty("localEntregaNombre").GetString().Should().Be("TERMINAL APM CALLAO");
        second.GetProperty("localRecojos").GetRawText().Should().Be(first.GetProperty("localRecojos").GetRawText(), "CA-XMS-007: iguales en cada envío");
        second.GetProperty("lugarEntregas").GetRawText().Should().Be(first.GetProperty("lugarEntregas").GetRawText());
    }

    /// <summary>El estado de un cliente como lo publica MDM, con una planta de código «0000001».</summary>
    private static SilEvent CustomerState(string name, Guid plant, string line)
    {
        var id = Guid.NewGuid();
        return new SilEvent(MdmPartyStateContract.EventType, id.ToString("D"), $$"""
            {
              "mdmReferenceId": "{{id}}", "sequence": 1, "code": "{{name}}", "name": "{{name}} S.A.C.", "status": "Active", "roles": [],
              "establishments": [
                { "mdmReferenceId": "{{Guid.NewGuid()}}", "code": "0000", "name": "Principal", "isPrincipal": true, "isActive": true, "isClosed": false,
                  "address": { "line1": "{{line}}", "district": "Piura", "ubigeo": "200101" },
                  "fillingSites": [ { "mdmReferenceId": "{{plant}}", "code": "0000001", "name": "PLANTA {{name}}", "status": "Active", "validFrom": "2024-01-01", "validTo": null } ] }
              ]
            }
            """);
    }

    /// <summary>Espera a que el lugar con ese id llegue de MDM a la proyección.</summary>
    private async Task ProjectedAsync(Guid place)
    {
        await using var db = broker.CreateContext();
        var deadline = DateTime.UtcNow + BrokerEnvironment.Patience;
        while (DateTime.UtcNow < deadline && !await db.MdmLocations.AnyAsync(l => l.MdmReferenceId == place, Cancel))
        {
            await Task.Delay(250, Cancel);
        }

        (await db.MdmLocations.AnyAsync(l => l.MdmReferenceId == place, Cancel)).Should().BeTrue("el consumidor de mdm.party.state lo proyecta");
    }

    [Fact]
    public async Task Releer_un_estado_de_MDM_ya_procesado_vuelve_a_proyectar_sus_lugares_con_su_id()
    {
        Require();
        var plant = Guid.NewGuid();
        var state = CustomerState("ESTE", plant, "Av. Este 3");
        await broker.PublishAsync(MdmPartyStateContract.Topic, state);
        await ProjectedAsync(plant);
        await using var db = broker.CreateContext();
        await db.MdmLocations.Where(l => l.MdmReferenceId == plant).ExecuteDeleteAsync(Cancel);

        // El mismo registro, con el mismo ce_id: lo que pasa al reiniciar el offset del grupo.
        await broker.PublishAsync(MdmPartyStateContract.Topic, state);

        await ProjectedAsync(plant);
    }

    private async Task<JsonElement> PlantAsync(Guid plant)
    {
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        var data = LogawareSeeds.Data(d =>
        {
            d["ubicaciones"]!["planta"] = "0000001";
            d["ubicaciones"]!["plantaId"] = plant.ToString("D");
        });
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, new LogawareSeeds.OrderVersion(1, data)));
        await ResultAsync(order);
        return JsonDocument.Parse(broker.Simulator.State.LastBodyOf(erp)!).RootElement.GetProperty("localRecojos")[1];
    }

    [Fact]
    public async Task Dos_clientes_con_el_mismo_codigo_de_planta_en_MDM_envian_cada_uno_su_direccion_a_LOGAWARE()
    {
        Require();
        var (norte, sur) = (Guid.NewGuid(), Guid.NewGuid());
        await broker.PublishAsync(MdmPartyStateContract.Topic, CustomerState("NORTE", norte, "Av. Norte 1"));
        await broker.PublishAsync(MdmPartyStateContract.Topic, CustomerState("SUR", sur, "Av. Sur 2"));
        await ProjectedAsync(norte);
        await ProjectedAsync(sur);

        var first = await PlantAsync(norte);
        var second = await PlantAsync(sur);

        first.GetProperty("localRecojoNombre").GetString().Should().Be("PLANTA NORTE");
        first.GetProperty("localRecojoDireccion").GetString().Should().Be("Av. Norte 1, Piura");
        second.GetProperty("localRecojoNombre").GetString().Should().Be("PLANTA SUR");
        second.GetProperty("localRecojoDireccion").GetString().Should().Be("Av. Sur 2, Piura");
    }

    [Fact]
    public async Task La_reentrega_con_el_mismo_ce_id_crea_una_sola_orden_en_LOGAWARE()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        var first = await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1));
        await ResultAsync(order);

        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1) with { MessageId = first });
        await DrainAsync();

        broker.ReadUntilEnd(TmsOrderAcknowledgementContract.Topic, order).Should().HaveCount(1);
        broker.Simulator.State.CallsOf(erp).Should().Be(1, "CA-XMS-002: el inbox deduplica y LOGAWARE no vuelve a ser llamado");
        broker.Simulator.State.Find(erp)!.Submissions.Should().Be(1);
    }

    [Fact]
    public async Task Una_version_menor_a_la_aplicada_se_descarta_sin_llamar_a_LOGAWARE()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 2));
        await ResultAsync(order);

        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, new LogawareSeeds.OrderVersion(1, LogawareSeeds.Data(d => d["contenedores"]![0]!["cantidad"] = 9))));
        await DrainAsync();

        broker.ReadUntilEnd(TmsOrderAcknowledgementContract.Topic, order).Should().HaveCount(1);
        broker.Simulator.State.CallsOf(erp).Should().Be(1, "CA-XMS-003");
        (await CorrelationAsync(order)).LastVersion.Value.Should().Be(Seeds.Version(2));
    }

    [Fact]
    public async Task Un_cambio_se_reenvia_completo_con_la_misma_clave_y_LOGAWARE_actualiza_sin_crear_otra()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1));
        var number = Body(await ResultAsync(order)).GetProperty("externalReference").GetString();

        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, new LogawareSeeds.OrderVersion(2, LogawareSeeds.Data(d => d["contenedores"]![0]!["cantidad"] = 5))));
        var acks = await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 2);

        Body(acks[1]).GetProperty("externalReference").GetString().Should().Be(number, "CA-XMS-009 y 014: la misma orden");
        broker.Simulator.State.Find(erp)!.Submissions.Should().Be(2);
        broker.Simulator.State.Orders.Count(o => o.ErpCodigo == erp).Should().Be(1);
        broker.Simulator.State.LastBodyOf(erp).Should().Contain("\"cantidad\":5");
    }

    /// <summary>D-058: POST de anulación como lo hace SIL (<c>HttpTmsOrderCancellation</c>), con la clave = el ce_id del envío.</summary>
    private async Task<(HttpStatusCode Status, JsonElement Body)> CancelAsync(Guid dispatch, string erp, string? senderEmail = SilPhoto.CancellerEmail)
    {
        using var client = broker.Host!.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, OrderCancellationEndpoints.Path.TrimStart('/'))
        {
            Content = JsonContent.Create(new { dispatchId = dispatch, serviceOrderCode = erp, serviceRequestCode = "SOL-1", action = "C", requestedBy = "sub-1", senderEmail }),
        };
        request.Headers.Add(OrderCancellationEndpoints.IdempotencyKeyHeader, dispatch.ToString("D"));
        request.Headers.Authorization = Support.TestUms.Bearer();
        using var response = await client.SendAsync(request, Cancel);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Cancel);
        return (response.StatusCode, body);
    }

    [Fact]
    public async Task La_anulacion_sincrona_llega_a_LOGAWARE_como_C_publica_el_acuse_cancelled_y_su_repeticion_no_vuelve_a_llamar()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        // D-061: el cliente del ejemplo del AsyncAPI llega con un RUC de SIL que no es el de LOGAWARE; la anulación usa el mapeado.
        var data = LogawareSeeds.Data(d => d["cliente"] = new JsonObject { ["codigo"] = "CLI-000245", ["ruc"] = "20512345678" });
        var sent = LogawareSeeds.Issued(order, erp, new LogawareSeeds.OrderVersion(1, data));
        await broker.PublishAsync(sent);
        var number = Body(await ResultAsync(order)).GetProperty("externalReference").GetString();

        var calls = broker.Simulator.State.CallsOf(erp);

        var (withoutMail, rejection) = await CancelAsync(sent.MessageId, erp, senderEmail: null);

        withoutMail.Should().Be(HttpStatusCode.UnprocessableEntity);
        rejection.GetProperty("reasonCode").GetString().Should().Be("ort06.contact.mail.missing");
        broker.Simulator.State.CallsOf(erp).Should().Be(calls, "sin correo no se llama a LOGAWARE");

        var (status, body) = await CancelAsync(sent.MessageId, erp);

        status.Should().Be(HttpStatusCode.OK, "la misma clave sirve: el rechazo de XMS no se guarda");
        body.GetProperty("outcome").GetString().Should().Be("ACCEPTED");
        body.GetProperty("externalReference").GetString().Should().Be(number);
        broker.Simulator.State.Find(erp)!.Cancelled.Should().BeTrue("CA-XMS-010");
        broker.Simulator.State.LastBodyOf(erp).Should().Contain("\"evento\":\"C\"")
            .And.Contain("\"clienteDctoIdentidadNumero\":\"20512345671\"", "D-061: la anulación lleva el documento mapeado")
            .And.NotContain("20512345678", "con fila vigente manda la fila y no viaja el RUC de SIL")
            .And.Contain($"\"contactoMail\":\"{SilPhoto.CancellerEmail}\"").And.Contain("\"planes\":[", "LOGAWARE pide la orden íntegra");
        var acks = await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 2);
        Header(acks[1], "ce_type").Should().Be(TmsOrderAcknowledgementContract.CancelledType, "ADR-0304 D8.6");
        Body(acks[1]).GetProperty("dispatchId").GetGuid().Should().Be(sent.MessageId);
        calls = broker.Simulator.State.CallsOf(erp);

        var (again, repeated) = await CancelAsync(sent.MessageId, erp);

        again.Should().Be(HttpStatusCode.OK);
        repeated.GetProperty("outcome").GetString().Should().Be("ACCEPTED");
        broker.Simulator.State.CallsOf(erp).Should().Be(calls, "ADR-0304 D8.5: la repetición devuelve lo guardado");
    }

    [Fact]
    public async Task Un_cliente_sin_mapeo_viaja_con_su_RUC_de_SIL_y_la_anulacion_lleva_el_mismo()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        var data = LogawareSeeds.Data(d => d["cliente"] = new JsonObject { ["ruc"] = "20104420282" });
        var sent = LogawareSeeds.Issued(order, erp, new LogawareSeeds.OrderVersion(1, data));
        await broker.PublishAsync(sent);

        Header(await ResultAsync(order), "ce_type").Should().Be(TmsOrderAcknowledgementContract.AcceptedType);
        broker.Simulator.State.LastBodyOf(erp).Should().Contain("\"clienteDctoIdentidadNumero\":\"20104420282\"", "ninguna fila de la semilla lo tiene y LOGAWARE lo conoce");

        var (status, _) = await CancelAsync(sent.MessageId, erp);

        status.Should().Be(HttpStatusCode.OK);
        broker.Simulator.State.LastBodyOf(erp).Should().Contain("\"evento\":\"C\"").And.Contain("\"clienteDctoIdentidadNumero\":\"20104420282\"");
    }

    [Fact]
    public async Task La_anulacion_de_una_orden_ya_planificada_es_422_con_el_motivo_y_la_de_un_envio_desconocido_es_409()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("PLANNED");
        var sent = LogawareSeeds.Issued(order, erp, 1);
        await broker.PublishAsync(sent);
        await ResultAsync(order);

        var (status, body) = await CancelAsync(sent.MessageId, erp);
        var (unknown, _) = await CancelAsync(Guid.NewGuid(), erp);

        status.Should().Be(HttpStatusCode.UnprocessableEntity);
        body.GetProperty("outcome").GetString().Should().Be("REJECTED");
        body.GetProperty("reasonCode").GetString().Should().Be("lgw.ort06.already_planned");
        body.GetProperty("reason").GetString().Should().NotBeNullOrWhiteSpace();
        unknown.Should().Be(HttpStatusCode.Conflict, "ADR-0304 D8.7: solo se anula un envío aceptado que XMS conoce");
    }

    [Theory]
    [InlineData("cantidad cero", "ort06.cargo.quantity.invalid")]
    [InlineData("cliente mapeado a un RUC inválido", "ort06.customer.ruc.invalid")]
    [InlineData("cliente mapeado a un RUC inexistente en LOGAWARE", "ort06.customer.not_found")]
    [InlineData("cliente sin mapeo con un RUC inválido", "ort06.customer.ruc.invalid")]
    [InlineData("cliente sin mapeo que LOGAWARE no conoce", "ort06.customer.not_found")]
    [InlineData("cliente sin mapeo vigente ni RUC", "ort06.homologation.missing")]
    [InlineData("cliente sin código ni RUC", "ort06.field.required")]
    [InlineData("transportista mapeado a un documento inexistente en LOGAWARE", "ort06.carrier.not_found")]
    [InlineData("transportista sin mapeo", "ort06.homologation.missing")]
    [InlineData("sin equivalencia", "ort06.homologation.missing")]
    [InlineData("valor que no cabe en LOGAWARE", "ort06.contract.length")]
    [InlineData("código de producto que no cabe y sin equivalencia", "ort06.contract.length")]
    [InlineData("sin producto", "ort06.field.required")]
    [InlineData("lugar dado de baja", "ort06.location.missing")]
    [InlineData("tipo de operación sin plantilla de tramos", "ort06.operation.unsupported")]
    [InlineData(WithoutSenderEmail, "ort06.contact.mail.missing")]
    public async Task Lo_que_no_cumple_se_rechaza_antes_de_llamar_y_el_rechazo_dice_el_motivo(string caso, string code)
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        var data = LogawareSeeds.Data(d =>
        {
            switch (caso)
            {
                case "cantidad cero": d["contenedores"]![0]!["cantidad"] = 0; break;
                case "cliente mapeado a un RUC inválido": d["cliente"]!["codigo"] = "CLI-RUCMALO"; break;
                case "cliente mapeado a un RUC inexistente en LOGAWARE": d["cliente"]!["codigo"] = "CLI-NOLGW"; break;
                case "cliente sin mapeo con un RUC inválido": d["cliente"] = new JsonObject { ["ruc"] = "20104420283" }; break;
                case "cliente sin mapeo que LOGAWARE no conoce": d["cliente"] = new JsonObject { ["ruc"] = "20600000005" }; break;
                case "cliente sin mapeo vigente ni RUC": d["cliente"] = new JsonObject { ["codigo"] = "CLI-BAJA" }; break;
                case "cliente sin código ni RUC": d["cliente"] = new JsonObject(); break;
                case "transportista mapeado a un documento inexistente en LOGAWARE": d["transportista"] = new JsonObject { ["codigo"] = "TRA-NOLGW" }; break;
                case "transportista sin mapeo": d["transportista"] = new JsonObject { ["codigo"] = "TRA-DESCONOCIDO" }; break;
                case "sin equivalencia": d["unidad"] = "NO-EXISTE"; break;
                case "valor que no cabe en LOGAWARE": d["categoriaCarga"] = "LARGA"; break;
                case "código de producto que no cabe y sin equivalencia": d["tipoCarga"] = new string('P', 21); break;
                case "sin producto": d.Remove("tipoCarga"); break;
                case "tipo de operación sin plantilla de tramos": d["tipoOperacion"] = "IMPO"; break;
                case WithoutSenderEmail: break;
                default: d["ubicaciones"]!["depositoTemporal"] = "DEP-BAJA-01"; break;
            }
        });
        var sender = caso == WithoutSenderEmail ? null : SilPhoto.SenderEmail;
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, new LogawareSeeds.OrderVersion(1, data) { SenderEmail = sender }));

        var result = await ResultAsync(order);

        Header(result, "ce_type").Should().Be(TmsOrderAcknowledgementContract.RejectedType, caso);
        var body = Body(result);
        body.GetProperty("reasonCode").GetString().Should().Be(code, caso);
        body.GetProperty("reason").GetString().Should().NotBeNullOrWhiteSpace();
        body.GetProperty("result").GetString().Should().Be("REJECTED", $"lo decidió {OriginOf(caso)}");
        broker.Simulator.State.CallsOf(erp).Should().Be(0, "CA-XMS-004 a 006: no sale ninguna llamada a ORT-06");
        broker.Simulator.State.Find(erp).Should().BeNull();
        (await CorrelationAsync(order)).Status.Should().Be(CorrelationStatus.Rejected);
    }

    private const string WithoutSenderEmail = "quien transfiere sin correo registrado";

    private static string OriginOf(string caso) => caso switch
    {
        "cliente mapeado a un RUC inexistente en LOGAWARE" or "cliente sin mapeo que LOGAWARE no conoce" or "transportista mapeado a un documento inexistente en LOGAWARE" => "provider",
        "sin equivalencia" or "valor que no cabe en LOGAWARE" or "código de producto que no cabe y sin equivalencia" or "lugar dado de baja" or "cliente mapeado a un RUC inválido"
            or "cliente sin mapeo con un RUC inválido" or "cliente sin mapeo vigente ni RUC" or "transportista sin mapeo" => "xms-homologation",
        _ => "xms-validation",
    };

    [Fact]
    public async Task Una_carga_seca_sin_transportista_ni_reefer_llega_sin_aire_acondicionado_temperatura_ni_transportista_y_con_dos_tramos()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        var data = LogawareSeeds.Data(d =>
        {
            d["contenedores"] = new JsonArray(new JsonObject { ["tipoIso"] = "40GP", ["cantidad"] = 1 });
            (d["categoriaCarga"], d["categoriaCargaNombre"]) = ("GRANO", "Grano");
            (d["tipoCarga"], d["tipoCargaNombre"]) = ("QUINUA", "Quinua");
            d["tipoEmbarque"] = "LCL";
            var places = d["ubicaciones"]!;
            (places["depositoTemporal"], places["depositoTemporalNombre"]) = ("PRINCIPAL", "RANSA COMERCIAL S.A.C.");
            (places["depositoTemporalDireccion"], places["depositoTemporalUbigeo"]) = ("Av. Argentina Nro. 2085", "070101");
            d.Remove("reefer");
            d.Remove("transportista");
        });
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, new LogawareSeeds.OrderVersion(1, data)));
        await ResultAsync(order);

        var header = JsonDocument.Parse(broker.Simulator.State.LastBodyOf(erp)!).RootElement;

        header.TryGetProperty("aireAcondicionado", out _).Should().BeFalse();
        header.GetProperty("categoriaCargaCodigoERP").GetString().Should().Be("GRANO");
        header.GetProperty("tipoCargaCodigoERP").GetString().Should().Be("QUINUA");
        header.TryGetProperty("temperatura", out _).Should().BeFalse();
        header.TryGetProperty("transportistaDctoIdentidadNumero", out _).Should().BeFalse();
        header.TryGetProperty("paquetes", out _).Should().BeFalse("paquetes[] no se envía hasta que SIL capture contenedores individuales");
        header.GetProperty("planes").GetArrayLength().Should().Be(2, "XMS arma siempre dos tramos");
        header.GetProperty("planes")[0].GetProperty("localRecojoNombre").GetString().Should().Be("RANSA COMERCIAL S.A.C.", "F-075: el nombre del depósito y no el de su dirección");
        header.GetProperty("localRecojos")[0].GetProperty("localRecojoNombre").GetString().Should().Be("RANSA COMERCIAL S.A.C.", "F-053");
        header.GetProperty("localRecojos")[0].GetProperty("localRecojoDireccion").GetString().Should().Be("Av. Argentina Nro. 2085", "sale de la foto de SIL: el código PRINCIPAL no está proyectado");
        header.GetProperty("ftlltl").GetString().Should().Be("L", "LCL es carga consolidada en la configuración que viaja con el host (F-008)");
        header.GetProperty("planes")[1].GetProperty("localEntregaNombre").GetString().Should().Be("TERMINAL APM CALLAO");
        header.GetProperty("cargas").EnumerateArray().Select(c => c.GetProperty("nombre").GetString()).Should().Equal(
            ["Contenedor 40GP Vacio", "Contenedor 40GP Lleno"], "el tramo 1 lleva el vacío y el 2 el lleno; sin tipo reefer, la carga es seca (D-056)");
    }

    [Fact]
    public async Task Una_orden_20RF_se_acepta_con_los_pesos_y_el_volumen_del_archivo_que_viaja_con_el_host()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        var data = LogawareSeeds.Data(d => d["contenedores"] = new JsonArray(new JsonObject { ["tipoIso"] = "20RF", ["cantidad"] = 2 }));
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, new LogawareSeeds.OrderVersion(1, data)));
        await ResultAsync(order);

        var body = broker.Simulator.State.LastBodyOf(erp);

        body.Should().NotBeNull("sin ficha para 20RF la orden se rechaza antes de llamar a LOGAWARE");
        JsonDocument.Parse(body!).RootElement.GetProperty("cargas").EnumerateArray()
            .Select(c => (c.GetProperty("nombre").GetString(), c.GetProperty("cantidad").GetInt32(), c.GetProperty("peso").GetDecimal(), c.GetProperty("volumen").GetDecimal()))
            .Should().Equal(("Contenedor 20RF Vacio", 2, 6200m, 56.6m), ("Contenedor 20RF Lleno", 2, 55000m, 56.6m));
    }

    [Fact]
    public async Task Una_carga_refrigerada_lleva_aire_acondicionado_sin_temperatura_ni_transportista_porque_SIL_no_los_trae()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1));
        await ResultAsync(order);

        var header = JsonDocument.Parse(broker.Simulator.State.LastBodyOf(erp)!).RootElement;

        header.GetProperty("aireAcondicionado").GetBoolean().Should().BeTrue("el contenedor 40RH es reefer (D-056)");
        header.GetProperty("tipoCargaCodigoERP").GetString().Should().Be("PALTA-HASS", "el producto no tiene equivalencia en las semillas: viaja el de SIL");
        header.GetProperty("tipoCargaNombre").GetString().Should().Be("Palta Hass");
        header.GetProperty("ftlltl").GetString().Should().Be("F", "F-008: SIL no trae la modalidad");
        header.GetProperty("prioridadNombre").GetString().Should().Be("MEDIA", "F-015: SIL no trae la prioridad");
        header.GetProperty("tipoServicioNombre").GetString().Should().Be("EXPO", "F-014");
        header.GetProperty("fechaInicioReq").GetString().Should().Be("2026-12-01T13:00:00", "F-024: el llenado en hora de Lima");
        header.GetProperty("localRecojos")[0].GetProperty("ventanaHorariaInicio").GetString().Should().Be("2026-12-01T09:00", "el retiro del vacío sigue 4 h antes del llenado");
        header.GetProperty("cargas").EnumerateArray().Should().OnlyContain(c => c.GetProperty("undCantidadNombre").GetString() == "CNT", "F-045");
        header.GetProperty("categoriaCargaCodigoERP").GetString().Should().Be("CAT-AGRO", "el tipo de producto AGRO tiene fila vigente y manda la fila");
        header.GetProperty("categoriaCargaNombre").GetString().Should().Be("Agroindustrial");
        header.TryGetProperty("temperatura", out _).Should().BeFalse("ServiceOrderSent no trae la temperatura reefer (D-056, G-031)");
        header.TryGetProperty("transportistaDctoIdentidadNumero", out _).Should().BeFalse("job.carrier es la naviera; sin transport.carrier no hay transportista (D-061)");
    }

    [Fact]
    public async Task Con_transporte_y_cliente_mapeados_viajan_los_documentos_de_LOGAWARE_y_no_los_RUC_de_SIL()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        var data = LogawareSeeds.Data(d =>
        {
            d["cliente"] = new JsonObject { ["codigo"] = "CLI-000245", ["ruc"] = "20512345678" };
            d["transportista"] = new JsonObject { ["codigo"] = "TRA-0001", ["ruc"] = "20512345671" };
        });
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, new LogawareSeeds.OrderVersion(1, data)));

        Header(await ResultAsync(order), "ce_type").Should().Be(TmsOrderAcknowledgementContract.AcceptedType);

        var header = JsonDocument.Parse(broker.Simulator.State.LastBodyOf(erp)!).RootElement;
        header.GetProperty("clienteDctoIdentidadNumero").GetString().Should().Be("20512345671", "el RUC de LOGAWARE de CLI-000245 (D-061)");
        header.GetProperty("transportistaDctoIdentidadNumero").GetString().Should().Be("20512345671", "el documento de LOGAWARE de TRA-0001, comprobado en PRO-01");
    }

    [Fact]
    public async Task Un_cliente_sin_codigo_se_mapea_por_su_RUC_de_SIL()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        var data = LogawareSeeds.Data(d => d["cliente"] = new JsonObject { ["ruc"] = "20601234565" });
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, new LogawareSeeds.OrderVersion(1, data)));

        Header(await ResultAsync(order), "ce_type").Should().Be(TmsOrderAcknowledgementContract.AcceptedType);

        JsonDocument.Parse(broker.Simulator.State.LastBodyOf(erp)!).RootElement
            .GetProperty("clienteDctoIdentidadNumero").GetString().Should().Be("20512345671", "la fila solo con RUC del cliente");
    }

    [Fact]
    public async Task Una_validacion_con_varios_fallos_los_publica_todos_a_la_vez_con_origen_y_conserva_codigo_y_motivo()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        var data = LogawareSeeds.Data(d =>
        {
            d["contenedores"]![0]!["cantidad"] = 0;
            d["cliente"] = new JsonObject();
        });
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, new LogawareSeeds.OrderVersion(1, data)));

        var body = Body(await ResultAsync(order));

        var reason = body.GetProperty("reason").GetString();
        reason.Should().Contain("ort06.cargo.quantity.invalid:").And.Contain("ort06.field.required:").And.Contain("(cliente)", "ADR-0304 D2.5: el motivo reúne todos");
        body.GetProperty("reasonCode").GetString().Should().BeOneOf("ort06.cargo.quantity.invalid", "ort06.field.required");
        broker.Simulator.State.CallsOf(erp).Should().Be(0);
    }

    [Fact]
    public async Task Un_codigo_sin_equivalencia_dice_cual_falta_en_el_rechazo()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        await broker.PublishAsync(LogawareSeeds.Issued(order, LogawareSeeds.Erp("ACC"), new LogawareSeeds.OrderVersion(1, LogawareSeeds.Data(d => d["centroCosto"] = "LIMA-NORTE"))));

        var body = Body(await ResultAsync(order));

        body.GetProperty("reason").GetString().Should().Contain("centro de costo").And.Contain("LIMA-NORTE");
    }

    [Fact]
    public async Task Con_el_token_vencido_en_LOGAWARE_XMS_se_autentica_de_nuevo_una_vez_y_la_orden_se_envia()
    {
        Require();
        var first = LogawareSeeds.NewOrderId();
        await broker.PublishAsync(LogawareSeeds.Issued(first, LogawareSeeds.Erp("ACC"), 1));
        await ResultAsync(first);
        var logins = broker.Simulator.State.Logins;
        using var http = new HttpClient { BaseAddress = new Uri(broker.Simulator.BaseUrl) };
        await http.PostAsync("/sim/expire-tokens", null, Cancel);
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");

        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1));
        var ack = await ResultAsync(order);

        Header(ack, "ce_type").Should().Be(TmsOrderAcknowledgementContract.AcceptedType);
        broker.Simulator.State.Logins.Should().Be(logins + 1, "CA-XMS-011 y 013: una sola re-autenticación");
        broker.Simulator.State.Find(erp)!.Submissions.Should().Be(1, "se repitió con el mismo erpCodigo sin duplicar");
    }

    [Fact]
    public async Task Un_rechazo_de_negocio_de_LOGAWARE_se_publica_con_sus_errores_y_no_se_reintenta()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("REJECT");
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1));

        var result = await ResultAsync(order);

        Header(result, "ce_type").Should().Be(TmsOrderAcknowledgementContract.RejectedType);
        var body = Body(result);
        body.GetProperty("reason").GetString().Should().Contain("rechazo de negocio simulado");
        broker.Simulator.State.CallsOf(erp).Should().Be(1, "CA-XMS-017: sin reintento");
        broker.ReadUntilEnd(LogawareBrokerEnvironment.LogawareDeadLetterTopic, order).Should().BeEmpty();
        var rejected = MovementsOf(erp).Should().Contain(e => Property(e, "MovementKind") == "Orden rechazada por LOGAWARE").Subject;
        Property(rejected, "MovementDetail").Should().Contain("rechazo de negocio simulado", "el motivo de LOGAWARE entra saneado en el log")
            .And.Contain("RUC ***").And.NotContain("20100412447", "el RUC que cita el tercero se tapa de punta a punta");
    }

    [Fact]
    public async Task Sin_localizador_de_SIL_las_lineas_de_movimiento_llevan_el_transactionId_acunado_que_vuelve_en_el_acuse()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1));

        var ack = await ResultAsync(order);

        var transaction = Header(ack, "unimar.transaction.id");
        transaction.Should().MatchRegex("^TX-[0-9]{4}-[0-9A-Z]{8}$", "SIL no lo manda: XMS acuña uno al consumir (ADR-0249)");
        var lines = MovementsOf(erp);
        lines.Select(e => Property(e, "MovementKind")).Should().Equal("Orden recibida de SIL", "Orden aceptada por LOGAWARE");
        Property(lines[1], "MovementCodes").Should().Contain(broker.Simulator.State.Find(erp)!.Number, "la línea lleva el n.° de ORT");
        Property(lines[1], "MovementDetail").Should().Be("-", "sin «sin número de ORT»");
        lines.Should().OnlyContain(e => e.Level == LogEventLevel.Information);
        lines.Should().OnlyContain(e => Property(e, "transactionId") == transaction, "ADR-0096 §2.1: el mismo localizador en el log y en el acuse");
        (await CorrelationAsync(order)).TransactionId.Value.Should().Be(transaction);
    }

    private List<LogEvent> MovementsOf(string code) =>
        [.. broker.Host!.Sink.Events.Where(e =>
            e.MessageTemplate.Text.StartsWith("Movimiento ·", StringComparison.Ordinal) && e.RenderMessage().Contains(code, StringComparison.Ordinal))];

    private static string? Property(LogEvent evento, string name) =>
        evento.Properties.TryGetValue(name, out var value) ? (value as ScalarValue)?.Value?.ToString() : null;

    [Fact]
    public async Task Un_cambio_sobre_una_orden_ya_planificada_se_rechaza_sin_reintento()
    {
        Require();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("PLANNED");
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1));
        await ResultAsync(order);

        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 2));
        var acks = await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 2);

        Header(acks[1], "ce_type").Should().Be(TmsOrderAcknowledgementContract.RejectedType);
        Body(acks[1]).GetProperty("reasonCode").GetString().Should().Be("lgw.ort06.already_planned");
        broker.Simulator.State.CallsOf(erp).Should().Be(2);
    }

    [Fact]
    public async Task Una_aceptacion_sin_numero_de_ORT_se_publica_igual_con_ORT_nula_y_se_cuenta()
    {
        Require();
        var alerts = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Name == "xms.orders.accepted_without_number")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>(OnMeasurement);
#pragma warning disable S107 // La forma de MeasurementCallback<T> la impone la BCL: 4 parámetros.
        void OnMeasurement(Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state) =>
            Interlocked.Add(ref alerts, (int)value);
#pragma warning restore S107
        listener.Start();
        broker.Host!.Sink.Clear();
        var order = LogawareSeeds.NewOrderId();
        await broker.PublishAsync(LogawareSeeds.Issued(order, LogawareSeeds.Erp("NONUM"), 1));

        var ack = await ResultAsync(order);

        Header(ack, "ce_type").Should().Be(TmsOrderAcknowledgementContract.AcceptedType);
        Body(ack).TryGetProperty("externalReference", out var number).Should().BeTrue("el cuerpo viaja completo, también con la ORT nula (B-15, G-037)");
        number.ValueKind.Should().Be(JsonValueKind.Null);
        alerts.Should().Be(1, "CA-XMS-016");
        broker.Host.Sink.Events.Should().Contain(e => e.Level == LogEventLevel.Warning && e.RenderMessage().Contains("sin número de ORT", StringComparison.Ordinal), "LOGAWARE sí devuelve el número: que falte es una anomalía");
    }

    [Fact]
    public async Task Una_falla_tecnica_que_se_recupera_sigue_normal_con_la_misma_clave()
    {
        Require();
        await Task.Delay(TimeSpan.FromMilliseconds(1500), Cancel);
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("500ONCE");
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1));

        var ack = await ResultAsync(order);

        Header(ack, "ce_type").Should().Be(TmsOrderAcknowledgementContract.AcceptedType);
        broker.Simulator.State.CallsOf(erp).Should().Be(2, "CA-XMS-018: primera falla técnica y reintento que acepta");
        broker.Simulator.State.Find(erp)!.Submissions.Should().Be(1);
    }

    [Fact]
    public async Task Con_LOGAWARE_caido_el_circuito_se_abre_la_orden_va_a_la_DLQ_con_alerta_y_el_flujo_se_retoma_cuando_responde()
    {
        Require();
        await Task.Delay(TimeSpan.FromMilliseconds(1500), Cancel);
        var opened = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Name == ResilienceMetrics.CircuitOpenedName)
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>(OnMeasurement);
#pragma warning disable S107 // La forma de MeasurementCallback<T> la impone la BCL: 4 parámetros.
        void OnMeasurement(Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state) =>
            Interlocked.Add(ref opened, (int)value);
#pragma warning restore S107
        listener.Start();
        var down = LogawareSeeds.NewOrderId();
        await broker.PublishAsync(LogawareSeeds.Issued(down, LogawareSeeds.Erp("500"), 1));
        await DrainAsync();

        var dead = (await broker.ReadAsync(LogawareBrokerEnvironment.LogawareDeadLetterTopic, down, 1)).Should().ContainSingle().Subject;

        Header(dead, "unimar.dlq.error-type").Should().Contain("InfrastructureFailureLimitExceeded", "CA-XMS-020: queda en la cola de errores con su identificador");
        dead.Message.Key.Should().Be(SilPhoto.JobId(down), "la DLQ conserva la clave de SIL: el id del expediente");
        opened.Should().BeGreaterThan(0, "CA-XMS-019: el circuit breaker del adaptador se abrió");
        var failed = broker.ReadUntilEnd(TmsOrderAcknowledgementContract.Topic, down).Should().ContainSingle("D-057: un acuse failed antes de la DLQ, nunca uno falso").Subject;
        Header(failed, "ce_type").Should().Be(TmsOrderAcknowledgementContract.FailedType);
        var later = LogawareSeeds.NewOrderId();
        await broker.PublishAsync(LogawareSeeds.Issued(later, LogawareSeeds.Erp("ACC"), 1));
        Header(await ResultAsync(later), "ce_type").Should().Be(TmsOrderAcknowledgementContract.AcceptedType);
    }

    [Fact]
    public async Task Una_respuesta_que_no_se_puede_interpretar_se_reintenta_en_sitio_y_agotado_el_techo_va_a_la_DLQ()
    {
        Require();
        await Task.Delay(TimeSpan.FromMilliseconds(1500), Cancel);
        var order = LogawareSeeds.NewOrderId();
        broker.Host!.Sink.Clear();
        await broker.PublishAsync(LogawareSeeds.Issued(order, LogawareSeeds.Erp("GARBAGE"), 1));
        await DrainAsync();

        var dead = (await broker.ReadAsync(LogawareBrokerEnvironment.LogawareDeadLetterTopic, order, 1)).Should().ContainSingle().Subject;

        Header(dead, "unimar.dlq.attempts").Should().Be("4", "la ejecución inicial y tres reintentos en sitio (D-008)");
        var errors = broker.Host.Sink.Events.Where(e => e.Level == LogEventLevel.Error && e.Properties.ContainsKey("stage")).ToList();
        errors.Should().ContainSingle("CA-XMS-024: una sola línea de error por fallo, con la etapa");
        errors.Should().OnlyContain(e => ((ScalarValue)e.Properties["stage"]).Value!.ToString() == "call");
        errors.Should().OnlyContain(e => e.Properties.ContainsKey("probableCause"));
    }

    [Fact]
    public async Task El_rastro_de_la_orden_se_filtra_por_codigo_familia_y_sistema_y_no_lleva_credenciales_ni_tokens()
    {
        Require();
        broker.Host!.Sink.Clear();
        var order = LogawareSeeds.NewOrderId();
        await broker.PublishAsync(LogawareSeeds.Issued(order, LogawareSeeds.Erp("ACC"), 1) with { TransactionId = "TX-2026-RASTR001" });
        await ResultAsync(order);

        var events = broker.Host.Sink.Events.ToList();

        Scalar(events, "adapterCode").Should().Contain("LGW-ORT-06");
        Scalar(events, "adapterFamily").Should().Contain("LGW-ORT");
        Scalar(events, "adapterSystem").Should().Contain("LGW");
        var rendered = string.Join('\n', events.Select(e => e.RenderMessage() + string.Join(' ', e.Properties.Select(p => p.Value.ToString()))));
        rendered.Should().NotContain("Bearer").And.NotContain("simulador", "RNF-XMS-07: ni credenciales ni tokens en los registros");
        (await CorrelationAsync(order)).TransactionId.Value.Should().Be("TX-2026-RASTR001", "CA-XMS-022: se reconstruye la vida de la orden por su localizador");
    }

    private static IReadOnlyList<string> Scalar(IEnumerable<LogEvent> events, string property) =>
        [.. events.Where(e => e.Properties.ContainsKey(property)).Select(e => ((ScalarValue)e.Properties[property]).Value?.ToString() ?? string.Empty)];
}
