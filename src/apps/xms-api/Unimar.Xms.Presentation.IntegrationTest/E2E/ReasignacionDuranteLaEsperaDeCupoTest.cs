using System.Text;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Infrastructure.Messaging;

namespace Unimar.Xms.Presentation.IntegrationTest.E2E;

/// <summary>
/// La espera de cupo con el consumidor de Confluent y un Kafka REALES: la partición se quita y vuelve al mismo consumidor mientras una orden está retenida.
/// </summary>
[Collection(BrokerCollection.Name)]
public sealed class ReasignacionDuranteLaEsperaDeCupoTest(BrokerEnvironment broker)
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task La_orden_retenida_se_entrega_una_sola_vez_y_en_orden()
    {
        Assert.SkipUnless(broker.IsAvailable, broker.UnavailableReason);
        var partition = await TopicWithOrdersAsync(3);
        using var inner = NewConsumer(partition.Topic);
        using var stopping = new CancellationTokenSource();
        var quota = new CallQuota(
            new CallQuotaOptions { Limit = 5, Window = TimeSpan.FromHours(1), PauseWithoutRetryAfter = TimeSpan.FromMinutes(10) },
            new CallProfile(5, TimeSpan.Zero),
            TimeProvider.System);
        quota.Close(TimeSpan.FromSeconds(20));
        var gated = QuotaGatedConsumer.Around(inner, new QuotaWatch(AdapterCode.Parse("LGW-ORT-06"), quota, stopping.Token), NullLogger.Instance);
        var consuming = Task.Run(() => Deliver(gated, expected: 3), Cancel);

        await UntilAsync(() => inner.Assignment.Contains(partition) && inner.Position(partition) == 1, "la primera orden está retenida");
        inner.Unsubscribe();
        await UntilAsync(() => !inner.Assignment.Contains(partition), "la partición se quitó");
        inner.Subscribe(partition.Topic);
        await UntilAsync(() => inner.Assignment.Contains(partition), "la partición volvió");
        quota.WaitForOrder().Should().BePositive("todo pasó durante la espera");

        (await consuming).Should().Equal(0, 1, 2);
    }

    /// <summary>De esto depende descartar la orden retenida: si la posición no se perdiera, se entregaría dos veces; si se perdiera sin reasignación, nunca.</summary>
    [Fact]
    public async Task La_posicion_de_lectura_aguanta_la_pausa_y_se_pierde_al_quitarse_la_particion()
    {
        Assert.SkipUnless(broker.IsAvailable, broker.UnavailableReason);
        var partition = await TopicWithOrdersAsync(2);
        using var consumer = NewConsumer(partition.Topic);
        PollUntil(consumer, () => consumer.Position(partition) == 1);

        consumer.Pause([partition]);
        for (var i = 0; i < 8; i++)
        {
            consumer.Consume(Step).Should().BeNull("está en pausa");
        }

        consumer.Position(partition).Value.Should().Be(1);
        consumer.Resume([partition]);
        consumer.Position(partition).Value.Should().Be(1);

        consumer.Unsubscribe();
        PollUntil(consumer, () => !consumer.Assignment.Contains(partition));
        consumer.Subscribe(partition.Topic);
        var redelivered = PollUntil(consumer, () => consumer.Assignment.Contains(partition));

        consumer.Position(partition).Should().Be(redelivered is null ? Offset.Unset : redelivered.Offset + 1);
        (redelivered ?? PollUntil(consumer, () => consumer.Position(partition) != Offset.Unset))!.Offset.Value.Should().Be(0, "no se confirmó nada");
    }

    // Como el anfitrión: confirma cada orden al terminarla y sigue. Al final sondea un poco más, por si llegara una repetida.
    private static List<long> Deliver(IConsumer<string, byte[]> consumer, int expected)
    {
        var delivered = new List<long>();
        var deadline = DateTime.UtcNow + BrokerEnvironment.Patience;
        while (DateTime.UtcNow < deadline)
        {
            if (consumer.Consume(Step) is not { } record)
            {
                continue;
            }

            delivered.Add(record.Offset.Value);
            consumer.Commit(record);
            if (delivered.Count == expected)
            {
                deadline = DateTime.UtcNow + TimeSpan.FromSeconds(3);
            }
        }

        return delivered;
    }

    private static ConsumeResult<string, byte[]>? PollUntil(IConsumer<string, byte[]> consumer, Func<bool> done)
    {
        var deadline = DateTime.UtcNow + BrokerEnvironment.Patience;
        while (DateTime.UtcNow < deadline)
        {
            var record = consumer.Consume(TimeSpan.FromMilliseconds(5));
            if (done())
            {
                return record;
            }
        }

        throw new TimeoutException("El consumidor no llegó a tiempo al estado esperado.");
    }

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + BrokerEnvironment.Patience;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"No se cumplió a tiempo: {what}.");
            }

            await Task.Delay(20, Cancel);
        }
    }

    private IConsumer<string, byte[]> NewConsumer(string topic)
    {
        // La configuración con que la shell crea los consumidores de los adaptadores.
        var settings = new KafkaOptions { BootstrapServers = broker.BootstrapServers, SecurityProtocol = KafkaSecurityProtocol.Plaintext, AllowPlaintext = true };
        var consumer = new ConsumerBuilder<string, byte[]>(KafkaClientConfiguration.Consumer(settings, $"grupo-{topic}", AutoOffsetReset.Earliest)).Build();
        consumer.Subscribe(topic);
        return consumer;
    }

    private async Task<TopicPartition> TopicWithOrdersAsync(int orders)
    {
        var topic = $"prueba-cupo-{Guid.NewGuid():N}";
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = broker.BootstrapServers }).Build();
        await admin.CreateTopicsAsync([new TopicSpecification { Name = topic, NumPartitions = 1, ReplicationFactor = 1 }]);
        using var producer = new ProducerBuilder<string, byte[]>(new ProducerConfig { BootstrapServers = broker.BootstrapServers, Acks = Acks.All }).Build();
        for (var i = 0; i < orders; i++)
        {
            await producer.ProduceAsync(
                topic,
                new Message<string, byte[]>
                {
                    Key = "k",
                    Value = [],
                    Headers = [new Header(CloudEventEnvelope.TypeHeader, Encoding.UTF8.GetBytes(ServiceOrderSentContract.EventType))],
                },
                Cancel);
        }

        return new TopicPartition(topic, 0);
    }
}
