using System.Diagnostics;
using System.Reflection;
using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Infrastructure.Messaging;

/// <summary>El cupo de llamadas de un adaptador y la señal de parada de su consumidor.</summary>
/// <param name="Adapter">El adaptador.</param>
/// <param name="Quota">Su cupo.</param>
/// <param name="Stopping">Se cancela justo antes de parar el consumidor.</param>
internal sealed record QuotaWatch(AdapterCode Adapter, CallQuota Quota, CancellationToken Stopping);

/// <summary>
/// Espera de cupo ANTES de entregar una orden al anfitrión de consumo de la shell. El anfitrión no tiene cómo aplazar un registro sin contarlo como
/// intento fallido (a los 10 va a la DLQ), y el manejador tiene su plazo. Aquí la orden todavía no se entregó: se retiene en la mano con todas las
/// particiones en pausa y se sigue sondeando, así que no gasta intentos, ni plazos, ni el circuito, y el bróker no expulsa al consumidor
/// (<c>max.poll.interval.ms</c>). Como nada se adelanta, el orden se conserva. Un reintento pendiente del anfitrión espera igual.
/// Lo usa solo el hilo del grupo; nace con cada consumidor.
/// </summary>
internal sealed partial class QuotaGate(IConsumer<string, byte[]> consumer, QuotaWatch watch, ILogger logger)
{
    private static readonly TimeSpan PollStep = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StoppingStep = TimeSpan.FromMilliseconds(50);
    private readonly HashSet<TopicPartition> _pausedByHost = [];

    /// <summary>El anfitrión pausó particiones: tiene un registro que reintentar.</summary>
    public void HostPaused(IEnumerable<TopicPartition> partitions) => _pausedByHost.UnionWith(partitions);

    /// <summary>El anfitrión reanudó particiones.</summary>
    public void HostResumed(IEnumerable<TopicPartition> partitions) => _pausedByHost.ExceptWith(partitions);

    /// <summary>
    /// Como <c>Consume</c>, pero no devuelve una orden mientras no quepa entera en el cupo. Al parar no devuelve nada más: lo retenido no se confirmó y se
    /// reentrega; entregar el registro siguiente confirmaría un offset posterior y la orden retenida se perdería.
    /// </summary>
    public ConsumeResult<string, byte[]>? Consume(TimeSpan timeout)
    {
        if (watch.Stopping.IsCancellationRequested)
        {
            Thread.Sleep(StoppingStep);
            return null;
        }

        if (_pausedByHost.Count > 0 && watch.Quota.WaitForOrder() > TimeSpan.Zero)
        {
            _pausedByHost.IntersectWith(consumer.Assignment);
            if (_pausedByHost.Count > 0)
            {
                Wait(null);
                return null;
            }
        }

        var record = consumer.Consume(timeout);
        return record?.Message is null || !IsOrder(record) || watch.Quota.WaitForOrder() <= TimeSpan.Zero ? record : Wait(record);
    }

    private static bool IsOrder(ConsumeResult<string, byte[]> record) =>
        CloudEventEnvelope.Read(record.Message.Headers, CloudEventEnvelope.TypeHeader) == ServiceOrderSentContract.EventType;

    private ConsumeResult<string, byte[]>? Wait(ConsumeResult<string, byte[]>? held)
    {
        var headers = held?.Message.Headers;
        var transaction = TransactionHeaders.Read(headers);
        using var scope = transaction is null ? null : logger.BeginScope(AdapterAttributes.LogScope(watch.Adapter, transaction));
        var order = held is null ? "un reintento" : CloudEventEnvelope.Read(headers, CloudEventEnvelope.IdHeader) ?? "sin id";
        var tags = AdapterAttributes.Tags(watch.Adapter);
        var started = Stopwatch.GetTimestamp();
        Waiting(logger, order, watch.Adapter.Value, watch.Quota.Used, watch.Quota.Limit, watch.Quota.Window, Math.Ceiling(watch.Quota.WaitForOrder().TotalMinutes));
        XmsTelemetry.OrdersWaitingQuota.Add(1, tags);
        Offset? rewoundTo;
        try
        {
            rewoundTo = PollUntilThereIsQuota(held?.TopicPartition);
        }
        finally
        {
            XmsTelemetry.OrdersWaitingQuota.Add(-1, tags);
            XmsTelemetry.OrderQuotaWait.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, tags);
        }

        if (watch.Stopping.IsCancellationRequested)
        {
            return null;
        }

        Released(logger, order, watch.Adapter.Value, Math.Round(Stopwatch.GetElapsedTime(started).TotalMinutes, 1));

        return held is not null && IsStillInHand(held, rewoundTo) ? held : null;
    }

    /// <summary>
    /// Si hay que entregar aquí el registro retenido. Si su partición se quitó durante la espera, el bróker lo reentrega a su dueño, aunque sea otra vez este
    /// consumidor, y entregarlo además aquí sería repetirlo. Solo se descarta si consta que el consumidor volverá a leerlo; ante la duda se entrega, porque
    /// una repetida la absorbe el inbox y una perdida no vuelve.
    /// </summary>
    /// <param name="held">El registro retenido.</param>
    /// <param name="rewoundTo">Dónde quedó su partición si durante la espera entregó algo y se rebobinó; <c>null</c> si no entregó nada.</param>
    private bool IsStillInHand(ConsumeResult<string, byte[]> held, Offset? rewoundTo)
    {
        if (!consumer.Assignment.Contains(held.TopicPartition))
        {
            return false;
        }

        // Sin rebobinar, la posición sigue justo detrás del retenido salvo que la partición se quitara: entonces se pierde y se lee desde lo confirmado.
        return rewoundTo is { } next ? next.Value > held.Offset.Value : consumer.Position(held.TopicPartition) == held.Offset + 1;
    }

    // Devuelve dónde quedó la partición del registro retenido si durante la espera entregó algo, que se rebobina.
    private Offset? PollUntilThereIsQuota(TopicPartition? heldPartition)
    {
        Offset? rewoundTo = null;
        var paused = new HashSet<TopicPartition>();
        while (!watch.Stopping.IsCancellationRequested && watch.Quota.WaitForOrder() is var wait && wait > TimeSpan.Zero)
        {
            PauseOpen(paused);
            if (PollOnce(wait < PollStep ? wait : PollStep) is { } slipped)
            {
                // Una partición recién reasignada vuelve sin pausa: su registro se rebobina y se pausa en la vuelta siguiente.
                consumer.Seek(slipped.TopicPartitionOffset);
                paused.Remove(slipped.TopicPartition);
                _pausedByHost.Remove(slipped.TopicPartition);
                rewoundTo = slipped.TopicPartition == heldPartition ? slipped.Offset : rewoundTo;
            }
        }

        var resume = consumer.Assignment.Where(paused.Contains).ToList();
        if (resume.Count > 0 && !watch.Stopping.IsCancellationRequested)
        {
            consumer.Resume(resume);
        }

        return rewoundTo;
    }

    // Pausa lo asignado que no esté ya en pausa y lo apunta en paused.
    private void PauseOpen(HashSet<TopicPartition> paused)
    {
        var open = consumer.Assignment.Where(p => !_pausedByHost.Contains(p) && !paused.Contains(p)).ToList();
        if (open.Count > 0)
        {
            consumer.Pause(open);
            paused.UnionWith(open);
        }
    }

    // Un error de lectura pasajero no puede salir de aquí: el anfitrión seguiría con el registro siguiente y el retenido se perdería.
    private ConsumeResult<string, byte[]>? PollOnce(TimeSpan timeout)
    {
        try
        {
            return consumer.Consume(timeout) is { Message: not null } record ? record : null;
        }
        catch (ConsumeException error) when (!error.Error.IsFatal)
        {
            PollFailed(logger, watch.Adapter.Value, error.Error.Code.ToString());
            Thread.Sleep(StoppingStep);
            return null;
        }
    }

    // Una propiedad estructurada por argumento: la plantilla impone la firma.
#pragma warning disable S107
    [LoggerMessage(Level = LogLevel.Warning, Message = "Espera cupo de llamadas a {Adapter}: {Order}. Van {Used} de {Limit} en la ventana de {Window}; sale sola en unos {Minutes} min y las demás esperan detrás.")]
    private static partial void Waiting(ILogger logger, string order, string adapter, int used, int limit, TimeSpan window, double minutes);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hay cupo de llamadas a {Adapter}: sigue {Order} tras esperar {Minutes} min.")]
    private static partial void Released(ILogger logger, string order, string adapter, double minutes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "El consumidor de {Adapter} no pudo leer mientras esperaba cupo ({Code}); se reintenta.")]
    private static partial void PollFailed(ILogger logger, string adapter, string code);
#pragma warning restore S107
}

/// <summary>El consumidor de Confluent con <see cref="QuotaGate"/> delante de <c>Consume</c>; el resto de la interfaz pasa tal cual.</summary>
internal class QuotaGatedConsumer : DispatchProxy
{
    private IConsumer<string, byte[]> _inner = null!;
    private QuotaGate _gate = null!;

    public static IConsumer<string, byte[]> Around(IConsumer<string, byte[]> inner, QuotaWatch watch, ILogger logger)
    {
        var proxy = Create<IConsumer<string, byte[]>, QuotaGatedConsumer>();
        var consumer = (QuotaGatedConsumer)(object)proxy;
        consumer._inner = inner;
        consumer._gate = new QuotaGate(inner, watch, logger);
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        if (targetMethod.Name == nameof(IConsumer<string, byte[]>.Consume) && args is [TimeSpan timeout])
        {
            return _gate.Consume(timeout);
        }

        // Sin envolver: el anfitrión distingue los fallos por el tipo de la excepción.
        var result = targetMethod.Invoke(_inner, BindingFlags.DoNotWrapExceptions, null, args, null);
        if (args is [IEnumerable<TopicPartition> partitions])
        {
            switch (targetMethod.Name)
            {
                case nameof(IConsumer<string, byte[]>.Pause):
                    _gate.HostPaused(partitions);
                    break;
                case nameof(IConsumer<string, byte[]>.Resume):
                    _gate.HostResumed(partitions);
                    break;
            }
        }

        return result;
    }
}

/// <summary>Crea los consumidores de un adaptador con cupo.</summary>
internal sealed class QuotaGatedConsumerFactory(IKafkaConsumerFactory inner, QuotaWatch watch, ILogger logger) : IKafkaConsumerFactory
{
    public IConsumer<string, byte[]> Create(string group, AutoOffsetReset autoOffsetReset, KafkaOptions settings) =>
        QuotaGatedConsumer.Around(inner.Create(group, autoOffsetReset, settings), watch, logger);
}

/// <summary>
/// El anfitrión de consumo de un adaptador con cupo. Al pararlo avisa antes a la espera de cupo, que corre dentro de <c>Consume</c> y no ve el token del
/// anfitrión: sin el aviso, ceder el liderazgo o apagar el proceso esperaría a que hubiera cupo.
/// </summary>
internal sealed class QuotaGatedConsumerHost : IHostedService, IDisposable
{
    private readonly CancellationTokenSource _stopping = new();
    private readonly KafkaConsumerHost _host;

    public QuotaGatedConsumerHost(IServiceProvider services, KafkaSubscriptionRegistry subscriptions, (AdapterCode Adapter, CallQuota Quota) limited)
    {
        var watch = new QuotaWatch(limited.Adapter, limited.Quota, _stopping.Token);
        var factory = new QuotaGatedConsumerFactory(
            services.GetRequiredService<IKafkaConsumerFactory>(), watch, services.GetRequiredService<ILoggerFactory>().CreateLogger<QuotaGate>());
        _host = ActivatorUtilities.CreateInstance<KafkaConsumerHost>(services, subscriptions, factory);
    }

    public Task StartAsync(CancellationToken cancellationToken) => _host.StartAsync(cancellationToken);

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        await _host.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        // Si la parada venció, el hilo del grupo aún consulta el token; tras disponer su fuente sigue diciendo que se canceló.
        _stopping.Cancel();
        _stopping.Dispose();
        _host.Dispose();
    }
}
