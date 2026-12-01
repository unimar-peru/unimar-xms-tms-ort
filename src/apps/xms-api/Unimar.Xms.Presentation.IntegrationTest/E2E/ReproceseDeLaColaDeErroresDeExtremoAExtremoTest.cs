using System.Text;
using Confluent.Kafka;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Orders;
using Unimar.Xms.Tools.DlqReplay;
using Unimar.Xms.Tools.DlqReplay.Kafka;

namespace Unimar.Xms.Presentation.IntegrationTest.E2E;

/// <summary>
/// La herramienta de repetición de la cola de errores (D-032) de extremo a extremo con Kafka y SQL Server REALES, el host completo y el
/// simulador de LOGAWARE: una orden que cayó a <c>dlq.xms-lgw-ort-06</c> por una falla del tercero, una vez restablecido, se repite
/// con la herramienta y termina aplicada UNA sola vez; repetirla de nuevo, o repetir una versión menor, no duplica nada. Sin Docker se salta.
/// </summary>
[Collection(LogawareBrokerCollection.Name)]
public sealed class ReproceseDeLaColaDeErroresDeExtremoAExtremoTest(LogawareBrokerEnvironment broker)
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private void Require() => Assert.SkipUnless(broker.IsAvailable, broker.UnavailableReason);

    private static string Header(ConsumeResult<string, byte[]> record, string name) =>
        Encoding.UTF8.GetString(record.Message.Headers.GetLastBytes(name));

    /// <summary>Publica un testigo al final y espera su acuse: todo lo anterior de la partición ya se procesó.</summary>
    private async Task DrainAsync()
    {
        var sentinel = LogawareSeeds.NewOrderId();
        await broker.PublishAsync(LogawareSeeds.Issued(sentinel, LogawareSeeds.Erp("ACC"), 1));
        (await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, sentinel, 1)).Should().HaveCount(1, "el testigo cierra la tanda");
    }

    private async Task<(int Code, string Output)> ReplayAsync(string erp)
    {
        var output = new StringWriter();
        var env = ToolEnvironment.System() with
        {
            Variables = name => name switch
            {
                KafkaSettings.BootstrapVariable => broker.BootstrapServers,
                KafkaSettings.ProtocolVariable => "Plaintext",
                KafkaSettings.AllowPlaintextVariable => "true",
                _ => null,
            },
            Output = output,
            Error = output,
            OpenLog = _ => TextWriter.Null,
        };
        var code = await ToolApp.RunAsync(["--adaptador", "LGW-ORT-06", "--ejecutar", "--erp-codigo", erp], env, Cancel);
        return (code, output.ToString());
    }

    /// <summary>Lleva una orden a la cola de errores: LOGAWARE responde 500 hasta abrir el circuito y la orden cae como fallo de infraestructura.</summary>
    private async Task<(string Order, string Erp)> OrderInTheDeadLetterQueueAsync(long version)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(1500), Cancel);
        var (order, erp) = (LogawareSeeds.NewOrderId(), LogawareSeeds.Erp("500"));
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, version) with { TransactionId = "TX-2026-0E0E0001" });
        await DrainAsync();
        var dead = (await broker.ReadAsync(LogawareBrokerEnvironment.LogawareDeadLetterTopic, order, 1)).Should().ContainSingle().Subject;
        Header(dead, "unimar.dlq.error-type").Should().Contain("InfrastructureFailureLimitExceeded");
        return (order, erp);
    }

    [Fact]
    public async Task Una_orden_de_la_cola_de_errores_repetida_tras_restablecer_LOGAWARE_termina_aplicada_una_sola_vez_y_repetirla_otra_vez_no_duplica()
    {
        Require();
        var (order, erp) = await OrderInTheDeadLetterQueueAsync(1);
        Header(broker.ReadUntilEnd(TmsOrderAcknowledgementContract.Topic, order).Should().ContainSingle("mientras LOGAWARE cae solo sale el acuse failed (D-057)").Subject, "ce_type")
            .Should().Be(TmsOrderAcknowledgementContract.FailedType);
        broker.Simulator.State.Find(erp).Should().BeNull();
        broker.Simulator.State.Recover(erp);
        await Task.Delay(TimeSpan.FromMilliseconds(1500), Cancel);

        var (code, output) = await ReplayAsync(erp);

        code.Should().Be(0, output);
        output.Should().Contain($"republicado: orden={order} erpCodigo={erp} transactionId=TX-2026-0E0E0001").And.Contain("Republicados=1");
        var acks = await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 2);
        acks.Should().HaveCount(2, "el failed de antes de la DLQ y el accepted del reproceso, tardío para SIL (ADR-0304 D4)");
        var ack = acks[1];
        Header(ack, "ce_type").Should().Be(TmsOrderAcknowledgementContract.AcceptedType);
        Header(ack, "unimar.transaction.id").Should().Be("TX-2026-0E0E0001", "el localizador viajó en las cabeceras repetidas");
        broker.Simulator.State.Find(erp)!.Submissions.Should().Be(1, "la orden se aplicó una sola vez en el tercero");
        await using (var db = broker.CreateContext())
        {
            var id = OrderId.Create(order).Value;
            (await db.Correlations.AsNoTracking().CountAsync(c => c.OrderId == id, Cancel)).Should().Be(1);
        }

        (await broker.ReadAsync(LogawareBrokerEnvironment.LogawareDeadLetterTopic, order, 1)).Should().ContainSingle("la cola de errores no se toca");

        var (again, _) = await ReplayAsync(erp);

        again.Should().Be(0);
        await DrainAsync();
        broker.ReadUntilEnd(TmsOrderAcknowledgementContract.Topic, order).Should().HaveCount(2, "ya aplicada: la repetición no vuelve a publicar un resultado");
        broker.Simulator.State.Find(erp)!.Submissions.Should().Be(1, "ni vuelve a llamar al tercero");
    }

    [Fact]
    public async Task Repetir_una_version_menor_que_la_ya_aplicada_se_descarta_sin_acuse_ni_llamada_al_tercero()
    {
        Require();
        var (order, erp) = await OrderInTheDeadLetterQueueAsync(1);
        broker.Simulator.State.Recover(erp);
        await Task.Delay(TimeSpan.FromMilliseconds(1500), Cancel);
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 2));
        (await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order, 2)).Should().HaveCount(2, "el failed de la versión 1 y el accepted de la 2");
        var calls = broker.Simulator.State.CallsOf(erp);

        var (code, output) = await ReplayAsync(erp);

        code.Should().Be(0, output);
        await DrainAsync();
        broker.ReadUntilEnd(TmsOrderAcknowledgementContract.Topic, order).Should().HaveCount(2, "la versión 1 repetida es menor que la 2 y se descarta sin acuse");
        broker.Simulator.State.CallsOf(erp).Should().Be(calls, "no hay llamada nueva a LOGAWARE");
    }
}
