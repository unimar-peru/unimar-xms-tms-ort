using System.Text;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using DotNet.Testcontainers.Builders;
using Testcontainers.Kafka;
using Unimar.Xms.Tools.DlqReplay.Kafka;

namespace Unimar.Xms.Tools.DlqReplay.IntegrationTest;

/// <summary>UN Kafka REAL por colección, con el topic de evento del expediente de SIL (3 particiones) y una cola de errores por adaptador de prueba. Sin Docker no falla: cada prueba se salta con el motivo.</summary>
public sealed class KafkaEnvironment : IAsyncLifetime
{
    public const string KafkaImage = "apache/kafka:4.3.1";
    public const string OriginTopic = "sil.job.event";

    private KafkaContainer? _kafka;

    public bool IsAvailable { get; private set; }

    public string UnavailableReason { get; private set; } = "contenedor no iniciado";

    public string BootstrapServers { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        try
        {
            _kafka = new KafkaBuilder(KafkaImage).WithVendor(KafkaVendor.ApacheSoftwareFoundation).WithKRaft().WithListener("localhost:19092")
                .WithEnvironment("KAFKA_AUTO_CREATE_TOPICS_ENABLE", "false").Build();
            await _kafka.StartAsync();
            BootstrapServers = _kafka.GetBootstrapAddress();
            await CreateTopicsAsync();
            IsAvailable = true;
        }
        catch (Exception ex) when (ex is DockerUnavailableException or InvalidOperationException or HttpRequestException)
        {
            UnavailableReason = $"Docker/Kafka no disponible: {ex.GetType().Name}: {ex.Message.Split('\n', 2)[0].Trim()}";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_kafka is not null)
        {
            await _kafka.DisposeAsync();
        }
    }

    /// <summary>El entorno de la herramienta apuntando a este Kafka (protocolo sin cifrar autorizado: es de pruebas).</summary>
    public Func<string, string?> Variables() => name => name switch
    {
        KafkaSettings.BootstrapVariable => BootstrapServers,
        KafkaSettings.ProtocolVariable => "Plaintext",
        KafkaSettings.AllowPlaintextVariable => "true",
        _ => null,
    };

    public static string DeadLetterTopic(string adapter) => $"dlq.xms-{adapter.ToLowerInvariant()}";

    /// <summary>Declara la cola de errores de un adaptador de prueba (una partición).</summary>
    public async Task EnsureDeadLetterTopicAsync(string adapter)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = BootstrapServers }).Build();
        try
        {
            await admin.CreateTopicsAsync([new TopicSpecification { Name = DeadLetterTopic(adapter), NumPartitions = 1, ReplicationFactor = 1 }]);
        }
        catch (CreateTopicsException ex) when (ex.Results.All(r => r.Error.Code == ErrorCode.TopicAlreadyExists))
        {
            // Ya existe: otra prueba del mismo adaptador la declaró.
        }
    }

    private async Task CreateTopicsAsync()
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (true)
        {
            try
            {
                using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = BootstrapServers }).Build();
                await admin.CreateTopicsAsync([new TopicSpecification { Name = OriginTopic, NumPartitions = 3, ReplicationFactor = 1 }]);
                return;
            }
            catch (CreateTopicsException ex) when (DateTime.UtcNow < deadline && ex.Results.Any(r => r.Error.IsError && r.Error.Code != ErrorCode.TopicAlreadyExists))
            {
                await Task.Delay(250);
            }
            catch (CreateTopicsException ex) when (ex.Results.All(r => r.Error.Code == ErrorCode.TopicAlreadyExists))
            {
                return;
            }
        }
    }

    /// <summary>Escribe en la cola de errores como lo hace el bloque de mensajería: clave y cabeceras de la orden más <c>unimar.dlq.*</c>.</summary>
    public async Task<DeliveryResult<byte[], byte[]>> ProduceAsync(string topic, Record record)
    {
        using var producer = new ProducerBuilder<byte[], byte[]>(new ProducerConfig { BootstrapServers = BootstrapServers, Acks = Acks.All }).Build();
        var message = new Message<byte[], byte[]> { Key = record.Key, Value = record.Value, Headers = record.Headers };
        if (record.Timestamp is { } at)
        {
            message.Timestamp = new Timestamp(at, TimestampType.CreateTime);
        }

        return await producer.ProduceAsync(topic, message);
    }

    /// <summary>Todo lo que hay en un topic, partición por partición, hasta el final.</summary>
    public IReadOnlyList<ConsumeResult<byte[], byte[]>> ReadAll(string topic)
    {
        using var consumer = new ConsumerBuilder<byte[], byte[]>(new ConsumerConfig
        {
            BootstrapServers = BootstrapServers, GroupId = $"lectura-{Guid.NewGuid():N}", EnableAutoCommit = false, EnablePartitionEof = true,
        }).Build();
        using var admin = new DependentAdminClientBuilder(consumer.Handle).Build();
        var partitions = admin.GetMetadata(topic, TimeSpan.FromSeconds(10)).Topics.Single().Partitions;
        var read = new List<ConsumeResult<byte[], byte[]>>();
        foreach (var partition in partitions)
        {
            consumer.Assign(new TopicPartitionOffset(topic, partition.PartitionId, Offset.Beginning));
            while (consumer.Consume(TimeSpan.FromSeconds(10)) is { } record && !record.IsPartitionEOF)
            {
                read.Add(record);
            }
        }

        return read;
    }

    /// <summary>Un registro a escribir.</summary>
    public sealed record Record(byte[] Key, byte[] Value, Headers Headers, DateTime? Timestamp);

    public static string Text(byte[]? bytes) => bytes is null ? string.Empty : Encoding.UTF8.GetString(bytes);
}

[CollectionDefinition(Name)]
public sealed class KafkaCollection : ICollectionFixture<KafkaEnvironment>
{
    public const string Name = "Kafka";
}
