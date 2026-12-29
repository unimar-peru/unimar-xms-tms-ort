using System.Text;
using Confluent.Kafka;
using Confluent.Kafka.Admin;
using DotNet.Testcontainers.Builders;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Testcontainers.Kafka;
using Testcontainers.MsSql;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Infrastructure.Persistence;
using Unimar.Xms.Presentation.IntegrationTest.Support;

namespace Unimar.Xms.Presentation.IntegrationTest.E2E;

/// <summary>El host de XMS completo (Kafka y SQL Server reales) con esperas cortas; cada adaptador encendido lo aporta una subclase.</summary>
public abstract class XmsHostFactory(string bootstrapServers, string connectionString) : WebApplicationFactory<Program>
{
    public CapturingSink Sink { get; } = new();

    /// <summary>La configuración propia del adaptador que la prueba enciende.</summary>
    protected abstract IReadOnlyDictionary<string, string> AdapterSettings();

    private Dictionary<string, string> Settings()
    {
        var settings = BaseSettings();
        foreach (var (key, value) in AdapterSettings())
        {
            settings[key] = value;
        }

        return settings;
    }

    private Dictionary<string, string> BaseSettings() => new()
    {
        ["ConnectionStrings:Xms"] = connectionString,
        ["Messaging:Kafka:BootstrapServers"] = bootstrapServers,
        ["Messaging:Kafka:SecurityProtocol"] = "Plaintext",
        ["Messaging:Kafka:AllowPlaintext"] = "true",
        ["Messaging:Kafka:RetryBaseDelay"] = "00:00:00.050",
        ["Messaging:Kafka:RetryMaxDelay"] = "00:00:00.200",
        ["Messaging:Kafka:InfrastructureProbeLimit"] = "4",
        ["Messaging:Kafka:InfrastructureCircuitFailureThreshold"] = "2",
        ["Messaging:Kafka:InfrastructureCircuitBreakDuration"] = "00:00:01",
        ["Messaging:Outbox:PollInterval"] = "00:00:00.200",
        ["Messaging:Outbox:LeadershipRetryInterval"] = "00:00:00.500",
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        // UseSetting y no ConfigureAppConfiguration: Program lee la configuración al registrar los servicios, antes de Build().
        foreach (var (key, value) in Settings())
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureServices(services => services.AddSingleton<ILogEventSink>(Sink));
        builder.WithTestUms();
    }
}

/// <summary>El host con el adaptador de eco <c>ECO-TST-00</c> encendido.</summary>
public sealed class EcoHostFactory(string bootstrapServers, string connectionString) : XmsHostFactory(bootstrapServers, connectionString)
{
    protected override IReadOnlyDictionary<string, string> AdapterSettings() => new Dictionary<string, string>
    {
        ["Xms:Adapters:ECO-TST-00:Enabled"] = "true",
        ["Xms:Adapters:ECO-TST-00:CircuitBreaker:MinimumThroughput"] = "2",
        ["Xms:Adapters:ECO-TST-00:CircuitBreaker:SamplingDuration"] = "00:00:01",
        ["Xms:Adapters:ECO-TST-00:CircuitBreaker:BreakDuration"] = "00:00:00.600",
        // D-036: el candado de líder con latidos de un segundo (4 s por omisión de relevo + 10 s de reintento serían esperas inútiles aquí).
        ["Xms:Adapters:ECO-TST-00:Leader:AcquireInterval"] = "00:00:01",
        ["Xms:Adapters:ECO-TST-00:Leader:HeartbeatInterval"] = "00:00:01",
        ["Xms:Adapters:ECO-TST-00:Leader:HeartbeatTimeout"] = "00:00:01",
    };
}

/// <summary>
/// UN Kafka y UN SQL Server REALES por colección, con los topics de XMS declarados (sin autocreación, ADR-0249), la base migrada
/// como lo hace quien despliega y el host de XMS en proceso. Sin Docker no falla: cada prueba se salta con el motivo.
/// </summary>
public class BrokerEnvironment : IAsyncLifetime
{
    public const string KafkaImage = "apache/kafka:4.3.1";
    public const string SqlImage = "mcr.microsoft.com/mssql/server:2022-latest";
    public const string DeadLetterTopic = "dlq.xms-eco-tst-00";

    /// <summary>Espera máxima de cada lectura de resultados.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private KafkaContainer? _kafka;
    private MsSqlContainer? _sql;

    public bool IsAvailable { get; private set; }

    public string UnavailableReason { get; private set; } = "contenedores no iniciados";

    public string BootstrapServers { get; private set; } = string.Empty;

    public string ConnectionString { get; private set; } = string.Empty;

    public XmsHostFactory? Host { get; private set; }

    /// <summary>Los topics que se declaran en el bróker (sin autocreación, ADR-0249).</summary>
    protected virtual string[] TopicsToCreate => [ServiceOrderSentContract.Topic, TmsOrderAcknowledgementContract.Topic, DeadLetterTopic];

    /// <summary>El host de XMS que prueba esta colección.</summary>
    protected virtual XmsHostFactory CreateHost() => new EcoHostFactory(BootstrapServers, ConnectionString);

    /// <summary>Datos que la colección necesita en la base ya migrada, antes de arrancar el host.</summary>
    protected virtual Task SeedAsync() => Task.CompletedTask;

    public virtual async ValueTask InitializeAsync()
    {
        try
        {
            _kafka = new KafkaBuilder(KafkaImage)
                .WithVendor(KafkaVendor.ApacheSoftwareFoundation)
                .WithKRaft()
                .WithListener("localhost:19092")
                .WithEnvironment("KAFKA_AUTO_CREATE_TOPICS_ENABLE", "false")
                .Build();
            _sql = new MsSqlBuilder(SqlImage).Build();
            await Task.WhenAll(_kafka.StartAsync(), _sql.StartAsync());
            BootstrapServers = _kafka.GetBootstrapAddress();
            ConnectionString = new SqlConnectionStringBuilder(_sql.GetConnectionString()) { InitialCatalog = "unimar_xms" }.ConnectionString;
            await using (var context = CreateContext())
            {
                await XmsDatabaseMigrator.MigrateAsync(context);
            }

            await SeedAsync();
            await CreateTopicsAsync(TopicsToCreate);
            Host = CreateHost();
            _ = Host.Server;
            IsAvailable = true;
        }
        catch (Exception ex) when (ex is DockerUnavailableException or SqlException or InvalidOperationException or HttpRequestException)
        {
            UnavailableReason = $"Docker/Kafka/SQL Server no disponible: {ex.GetType().Name}: {ex.Message.Split('\n', 2)[0].Trim()}";
        }
    }

    public virtual async ValueTask DisposeAsync()
    {
        if (Host is not null)
        {
            await Host.DisposeAsync();
        }

        if (_kafka is not null)
        {
            await _kafka.DisposeAsync();
        }

        if (_sql is not null)
        {
            await _sql.DisposeAsync();
        }
    }

    public XmsDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<XmsDbContext>().UseSqlServer(ConnectionString, XmsDbContext.ConfigureSqlServer).Options);

    /// <summary>Declara topics de una partición, reintentando mientras el bróker recién iniciado sigue <i>fenced</i>.</summary>
    private async Task CreateTopicsAsync(params string[] topics)
    {
        var pending = topics.ToList();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (true)
        {
            try
            {
                using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = BootstrapServers }).Build();
                await admin.CreateTopicsAsync(pending.Select(t => new TopicSpecification { Name = t, NumPartitions = 1, ReplicationFactor = 1 }));
                return;
            }
            catch (CreateTopicsException ex)
            {
                var failed = ex.Results.Where(r => r.Error.Code != ErrorCode.TopicAlreadyExists && r.Error.IsError).Select(r => r.Topic).ToHashSet(StringComparer.Ordinal);
                if (failed.Count == 0)
                {
                    return;
                }

                if (DateTime.UtcNow >= deadline)
                {
                    throw;
                }

                pending = [.. pending.Where(failed.Contains)];
                await Task.Delay(250);
            }
        }
    }

    /// <summary>Publica un evento de SIL como lo haría SIL: CloudEvents en modo binario, clave = id de la orden y el baggage W3C.</summary>
    public async Task<Guid> PublishAsync(SilEvent sil)
    {
        ArgumentNullException.ThrowIfNull(sil);
        Remember(sil);
        return await PublishAsync(ServiceOrderSentContract.Topic, sil);
    }

    /// <summary>Publica un evento en otro topic, como el estado de una empresa de MDM.</summary>
    public async Task<Guid> PublishAsync(string topic, SilEvent source)
    {
        var (id, message) = Build(source);
        using var producer = NewProducer();
        await producer.ProduceAsync(topic, message);
        return id;
    }

    /// <summary>Publica muchos eventos de SIL seguidos con UN productor: una ráfaga real (la carga masiva), no un goteo de un productor por evento.</summary>
    public async Task PublishBurstAsync(IEnumerable<SilEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        using var producer = NewProducer();
        var deliveries = events.Select(sil =>
        {
            Remember(sil);
            return producer.ProduceAsync(ServiceOrderSentContract.Topic, Build(sil).Message);
        }).ToList();
        await Task.WhenAll(deliveries);
    }

    // El acuse (ADR-0304, D-057) va con clave = dispatchId y la entrada y su DLQ con clave = id del expediente: para leer por la orden, se recuerda de qué orden es cada clave.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _orderOfDispatch = new(StringComparer.Ordinal);

    private void Remember(SilEvent sil)
    {
        _orderOfDispatch[sil.MessageId.ToString("D")] = sil.Order;
        _orderOfDispatch[sil.Key] = sil.Order;
    }

    /// <summary>Si el registro es de la orden <paramref name="key"/>: por su clave o, en el acuse, por el envío que lo originó.</summary>
    private bool IsOf(ConsumeResult<string, byte[]> record, string key) =>
        record.Message.Key == key || (_orderOfDispatch.TryGetValue(record.Message.Key ?? string.Empty, out var order) && order == key);

    private IProducer<string, byte[]> NewProducer() =>
        new ProducerBuilder<string, byte[]>(new ProducerConfig { BootstrapServers = BootstrapServers, Acks = Acks.All }).Build();

    private static (Guid Id, Message<string, byte[]> Message) Build(SilEvent sil)
    {
        var id = sil.MessageId;
        var headers = new Headers
        {
            { "ce_specversion", "1.0"u8.ToArray() },
            { "ce_id", Encoding.UTF8.GetBytes(id.ToString("D")) },
            { "ce_source", "sil"u8.ToArray() },
            { "ce_type", Encoding.UTF8.GetBytes(sil.Type) },
            { "ce_time", Encoding.UTF8.GetBytes(DateTime.UtcNow.ToString("O")) },
            { "content-type", "application/json"u8.ToArray() },
        };
        if (sil.TransactionId is not null)
        {
            headers.Add("baggage", Encoding.UTF8.GetBytes($"unimar.transaction.id={sil.TransactionId}"));
        }

        return (id, new Message<string, byte[]> { Key = sil.Key, Value = Encoding.UTF8.GetBytes(sil.Body), Headers = headers });
    }

    /// <summary>Lo que hay ya en la partición 0 con la clave dada, hasta el final; para las aserciones de ausencia, tras un testigo.</summary>
    public IReadOnlyList<ConsumeResult<string, byte[]>> ReadUntilEnd(string topic, string key)
    {
        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
        {
            BootstrapServers = BootstrapServers, GroupId = $"lectura-{Guid.NewGuid():N}", EnableAutoCommit = false, EnablePartitionEof = true,
        }).Build();
        consumer.Assign(new TopicPartitionOffset(topic, 0, Offset.Beginning));
        var read = new List<ConsumeResult<string, byte[]>>();
        var deadline = DateTime.UtcNow + Patience;
        while (DateTime.UtcNow < deadline)
        {
            var record = consumer.Consume(TimeSpan.FromMilliseconds(500));
            if (record is { IsPartitionEOF: true })
            {
                break;
            }

            if (record is not null && IsOf(record, key))
            {
                read.Add(record);
            }
        }

        return read;
    }

    /// <summary>Espera hasta <paramref name="expected"/> registros de la partición 0 con la clave dada.</summary>
    public async Task<IReadOnlyList<ConsumeResult<string, byte[]>>> ReadAsync(string topic, string key, int expected)
    {
        using var consumer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig { BootstrapServers = BootstrapServers, GroupId = $"lectura-{Guid.NewGuid():N}", EnableAutoCommit = false }).Build();
        consumer.Assign(new TopicPartitionOffset(topic, 0, Offset.Beginning));
        var read = new List<ConsumeResult<string, byte[]>>();
        var deadline = DateTime.UtcNow + Patience;
        while (DateTime.UtcNow < deadline && read.Count < expected)
        {
            if (consumer.Consume(TimeSpan.FromMilliseconds(250)) is { IsPartitionEOF: false } record && IsOf(record, key))
            {
                read.Add(record);
            }

            await Task.Yield();
        }

        return read;
    }
}

[CollectionDefinition(Name)]
public sealed class BrokerCollection : ICollectionFixture<BrokerEnvironment>
{
    public const string Name = "Broker";
}
