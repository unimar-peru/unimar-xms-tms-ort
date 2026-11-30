using System.Data.Common;
using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Health;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure.Messaging;

/// <summary>La base de XMS responde: una consulta corta (<c>SELECT 1</c>) con plazo propio, en su propio ámbito.</summary>
internal sealed class SqlReadinessProbe(IServiceScopeFactory scopes) : IReadinessProbe
{
    /// <summary>Plazo de la consulta: menor que el tope total de <see cref="ReadinessChecker"/>.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public string Name => "sql";

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Timeout);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<XmsDbContext>();
        try
        {
            _ = await db.Database.SqlQuery<int>($"SELECT 1 AS [Value]").FirstAsync(limit.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is DbException or OperationCanceledException or InvalidOperationException)
        {
            return false;
        }
    }
}

/// <summary>
/// El bróker responde: pide la metadata del clúster con plazo y recuerda el resultado un rato, para que la sonda del orquestador (cada
/// pocos segundos, en cada réplica) no abra una conexión al bróker por consulta. Sin <c>Messaging:Kafka:BootstrapServers</c> no aplica y
/// está lista (el arranque ya exige Kafka si hay adaptadores encendidos).
/// </summary>
internal sealed class KafkaReadinessProbe : IReadinessProbe
{
    /// <summary>Cuánto vale un resultado: dentro de lo que pide el estándar (10 a 15 s).</summary>
    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(12);

    /// <summary>Plazo de la petición de metadata.</summary>
    public static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(3);

    private readonly IOptions<KafkaOptions> _kafka;
    private readonly TimeProvider _time;
    private readonly Func<KafkaOptions, TimeSpan, bool> _metadata;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (bool Ready, DateTimeOffset ExpiresAt)? _cached;

    public KafkaReadinessProbe(IOptions<KafkaOptions> kafka, TimeProvider time)
        : this(kafka, time, ClusterAnswers)
    {
    }

    /// <summary>Costura de pruebas: quién pide la metadata (la real habla con el bróker).</summary>
    internal KafkaReadinessProbe(IOptions<KafkaOptions> kafka, TimeProvider time, Func<KafkaOptions, TimeSpan, bool> metadata)
    {
        _kafka = kafka;
        _time = time;
        _metadata = metadata;
    }

    public string Name => "kafka";

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        var options = _kafka.Value;
        if (!options.IsEnabled)
        {
            return true;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            if (_cached is { } cached && now < cached.ExpiresAt)
            {
                return cached.Ready;
            }

            var ready = await Task.Run(() => _metadata(options, MetadataTimeout), cancellationToken).ConfigureAwait(false);
            _cached = (ready, now + CacheDuration);
            return ready;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool ClusterAnswers(KafkaOptions options, TimeSpan timeout)
    {
        try
        {
            using var admin = new AdminClientBuilder(KafkaClientConfiguration.Admin(options)).Build();
            return admin.GetMetadata(timeout).Brokers.Count > 0;
        }
        catch (KafkaException)
        {
            return false;
        }
    }
}
