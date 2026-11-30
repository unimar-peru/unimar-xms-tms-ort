using Confluent.Kafka;
using Unimar.Xms.Tools.DlqReplay.Replay;

namespace Unimar.Xms.Tools.DlqReplay.Kafka;

/// <summary>
/// Publica con el productor idempotente y confirmación de todas las réplicas (<c>acks=all</c>), mensaje a mensaje y esperando cada
/// confirmación: el orden por clave que la partición garantiza no se pierde. El productor se crea al primer uso, así que un simulacro
/// no abre ninguna conexión de escritura.
/// </summary>
public sealed class KafkaReplayPublisher(KafkaSettings settings) : IReplayPublisher, IDisposable
{
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(10);
    private readonly Lazy<IProducer<byte[], byte[]>> _producer = new(() => Build(settings));

    /// <inheritdoc />
    public async Task<DeliveryRecord> PublishAsync(string topic, ReplayMessage message, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topic);
        ArgumentNullException.ThrowIfNull(message);
        var headers = new Headers();
        foreach (var header in message.Headers)
        {
            headers.Add(header.Name, header.Value);
        }

        try
        {
            var result = await _producer.Value
                .ProduceAsync(topic, new Message<byte[], byte[]> { Key = message.Key, Value = message.Value!, Headers = headers }, cancellationToken)
                .ConfigureAwait(false);
            return new DeliveryRecord(result.Topic, result.Partition.Value, result.Offset.Value);
        }
        catch (ProduceException<byte[], byte[]> error)
        {
            throw new ReplayPublishException($"el bróker no confirmó la publicación en {topic}: {error.Error.Reason}", error);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_producer.IsValueCreated)
        {
            return;
        }

        _producer.Value.Flush(FlushTimeout);
        _producer.Value.Dispose();
    }

    private static IProducer<byte[], byte[]> Build(KafkaSettings settings)
    {
        var config = new ProducerConfig
        {
            Acks = Acks.All,
            EnableIdempotence = true,
            MessageTimeoutMs = 30_000,
            ClientId = "xms-dlq-replay",
        };
        settings.Apply(config);
        return new ProducerBuilder<byte[], byte[]>(config).Build();
    }
}
