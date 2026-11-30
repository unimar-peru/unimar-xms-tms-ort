using Confluent.Kafka;
using Unimar.Xms.Tools.DlqReplay.Replay;

namespace Unimar.Xms.Tools.DlqReplay.Kafka;

/// <summary>No se pudo leer la cola de errores (topic inexistente, bróker inaccesible, tiempo agotado).</summary>
public sealed class DeadLetterReadException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Lee una cola de errores con un consumidor asignado a mano (sin grupo de consumo del adaptador, sin confirmar posiciones): leerla
/// no la modifica ni mueve el avance de nadie. Lee cada partición desde su inicio hasta el final que tenía al empezar.
/// </summary>
public sealed class KafkaDeadLetterSource(KafkaSettings settings) : IDeadLetterSource
{
    private static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PollTimeout = TimeSpan.FromSeconds(5);
    private const int MaxIdlePolls = 6;

    /// <inheritdoc />
    public IEnumerable<DeadLetter> Read(string topic, OffsetRange range, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topic);
        ArgumentNullException.ThrowIfNull(range);
        return ReadAll(topic, range, cancellationToken);
    }

    private IEnumerable<DeadLetter> ReadAll(string topic, OffsetRange range, CancellationToken cancellationToken)
    {
        var config = new ConsumerConfig
        {
            // Un grupo propio y efímero que nunca confirma: el broker lo exige, no lleva a ninguna posición.
            GroupId = $"xms-dlq-replay-{Guid.NewGuid():N}",
            EnableAutoCommit = false,
            EnablePartitionEof = true,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            ClientId = "xms-dlq-replay",
        };
        settings.Apply(config);
        using var consumer = new ConsumerBuilder<byte[], byte[]>(config).Build();
        foreach (var partition in PartitionsOf(consumer, topic))
        {
            foreach (var letter in ReadPartition(consumer, new PartitionRead(partition, range), cancellationToken))
            {
                yield return letter;
            }
        }
    }

    private static List<TopicPartition> PartitionsOf(IConsumer<byte[], byte[]> consumer, string topic)
    {
        try
        {
            using var admin = new DependentAdminClientBuilder(consumer.Handle).Build();
            var metadata = admin.GetMetadata(topic, MetadataTimeout).Topics.Single();
            if (metadata.Error.IsError)
            {
                throw new DeadLetterReadException($"No se pudo leer el topic {topic}: {metadata.Error.Reason}");
            }

            return [.. metadata.Partitions.OrderBy(p => p.PartitionId).Select(p => new TopicPartition(topic, p.PartitionId))];
        }
        catch (KafkaException error)
        {
            throw new DeadLetterReadException($"No hay conexión con Kafka para leer {topic}: {error.Error.Reason}", error);
        }
    }

    private sealed record PartitionRead(TopicPartition Partition, OffsetRange Range);

    private static IEnumerable<DeadLetter> ReadPartition(IConsumer<byte[], byte[]> consumer, PartitionRead read, CancellationToken cancellationToken)
    {
        var partition = read.Partition;
        var (start, end) = Bounds(consumer, read);
        if (start >= end)
        {
            yield break;
        }

        consumer.Assign(new TopicPartitionOffset(partition, start));
        var idle = 0;
        while (idle < MaxIdlePolls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = Consume(consumer);
            if (result is null)
            {
                idle++;
                continue;
            }

            idle = 0;
            if (result.IsPartitionEOF || result.Offset >= end)
            {
                yield break;
            }

            yield return ToDeadLetter(result);
        }

        throw new DeadLetterReadException($"Tiempo agotado leyendo {partition.Topic}[{partition.Partition.Value}]: el bróker dejó de responder.");
    }

    private static ConsumeResult<byte[], byte[]>? Consume(IConsumer<byte[], byte[]> consumer)
    {
        try
        {
            return consumer.Consume(PollTimeout);
        }
        catch (ConsumeException error)
        {
            throw new DeadLetterReadException($"Error leyendo la cola de errores: {error.Error.Reason}", error);
        }
    }

    private static (long Start, long End) Bounds(IConsumer<byte[], byte[]> consumer, PartitionRead read)
    {
        var (partition, range) = (read.Partition, read.Range);
        try
        {
            var marks = consumer.QueryWatermarkOffsets(partition, MetadataTimeout);
            var start = Math.Max(marks.Low.Value, range.From ?? marks.Low.Value);
            var end = range.To is { } to ? Math.Min(marks.High.Value, to + 1) : marks.High.Value;
            return (start, end);
        }
        catch (KafkaException error)
        {
            throw new DeadLetterReadException($"No se pudo consultar {partition.Topic}[{partition.Partition.Value}]: {error.Error.Reason}", error);
        }
    }

    private static DeadLetter ToDeadLetter(ConsumeResult<byte[], byte[]> result) => new(
        result.Topic,
        result.Partition.Value,
        result.Offset.Value,
        result.Message.Timestamp.UtcDateTime,
        result.Message.Key,
        result.Message.Value,
        [.. result.Message.Headers.Select(h => new MessageHeader(h.Key, h.GetValueBytes()))]);
}
