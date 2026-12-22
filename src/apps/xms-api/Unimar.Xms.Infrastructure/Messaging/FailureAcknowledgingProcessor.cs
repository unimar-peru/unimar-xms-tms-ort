using System.Collections.Concurrent;
using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Unimar.Shells.Net.Messaging;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Infrastructure.Messaging;

/// <summary>
/// Decorador del procesador de registros (D-057): cuando un intento falla, aplica la MISMA política que el anfitrión de consumo de la shell
/// (<see cref="ConsumerFailurePolicy"/>, con el clasificador de XMS y <see cref="KafkaOptions"/>) y, si el registro va a ir a la DLQ, deja
/// antes el acuse <c>failed</c> de ADR-0304 D2.2 (<see cref="DeliveryFailures"/>). Luego relanza: la DLQ la sigue decidiendo el bloque.
/// Lleva la cuenta de intentos por registro en memoria, como el anfitrión; un reinicio la pierde en los dos lados. Lo que no es un
/// <c>ServiceOrderSent</c> legible con su envío no tiene a quién acusar y solo se registra.
/// </summary>
internal sealed partial class FailureAcknowledgingProcessor(IKafkaRecordProcessor inner, DeadLetterAcknowledger acknowledger) : IKafkaRecordProcessor
{
    public async Task<bool> ProcessAsync(string group, ConsumeResult<string, byte[]> record, int attempt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        try
        {
            var duplicate = await inner.ProcessAsync(group, record, attempt, cancellationToken).ConfigureAwait(false);
            acknowledger.Forget(group, record);
            return duplicate;
        }
        catch (Exception error)
        {
            await acknowledger.ObserveAsync(group, record, error).ConfigureAwait(false);
            throw;
        }
    }
}

/// <summary>Decide si un intento fallido termina en la DLQ y, si es así, deja el acuse <c>failed</c>.</summary>
internal sealed partial class DeadLetterAcknowledger(DeadLetterPolicy policy, IServiceScopeFactory scopes, ILogger<DeadLetterAcknowledger> logger)
{
    private readonly ConcurrentDictionary<(string Group, string Topic, int Partition, long Offset), DeliveryAttempts> _attempts = new();

    /// <summary>El registro se aplicó (o era duplicado): su cuenta se olvida.</summary>
    public void Forget(string group, ConsumeResult<string, byte[]> record) => _attempts.TryRemove(KeyOf(group, record), out _);

    /// <summary>Cuenta el intento fallido y, si la política lo manda a la DLQ, deja el acuse <c>failed</c>. Nunca lanza.</summary>
    public async Task ObserveAsync(string group, ConsumeResult<string, byte[]> record, Exception error)
    {
        var key = KeyOf(group, record);
        var current = _attempts.GetValueOrDefault(key);
        var (deadLetter, permanent, next) = policy.Decide(error, current);
        if (!deadLetter)
        {
            _attempts[key] = next;
            return;
        }

        _attempts.TryRemove(key, out _);
        try
        {
            if (DeliveryOf(group, record, permanent) is { } delivery)
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<DeliveryFailures>().RecordAsync(delivery, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            // El acuse no puede tapar la DLQ: si no se pudo dejar, la entrega va igual a la DLQ y su alerta la escala (ADR-0304 D7).
            NotAcknowledged(logger, record.Topic, record.Offset.Value, failure.GetType().Name);
        }
    }

    private static (string, string, int, long) KeyOf(string group, ConsumeResult<string, byte[]> record) =>
        (group, record.Topic, record.Partition.Value, record.Offset.Value);

    private static DeadLetteredDelivery? DeliveryOf(string group, ConsumeResult<string, byte[]> record, bool permanent)
    {
        var adapter = AdapterNaming.CodeOfGroup(group);
        var headers = record.Message.Headers;
        if (adapter.IsFailure
            || CloudEventEnvelope.Read(headers, CloudEventEnvelope.TypeHeader) != ServiceOrderSentContract.EventType
            || !Guid.TryParse(CloudEventEnvelope.Read(headers, CloudEventEnvelope.IdHeader), out var messageId)
            || Read(record.Message.Value) is not { } message)
        {
            return null;
        }

        var expected = AdapterCatalog.TargetSystemOf(adapter.Value);
        var dispatch = OrderRequestFactory.DispatchOf(message, messageId);
        if (dispatch is null || !string.Equals(dispatch.TargetSystemCode, expected, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var transaction = TransactionHeaders.Read(headers) ?? TransactionId.Next(TimeProvider.System);
        return new DeadLetteredDelivery(dispatch, new AcknowledgementTrace(adapter.Value, transaction), permanent)
        {
            JobCode = ServiceOrderSentPhoto.Text(message.Job, "code"),
            OrderId = ServiceOrderSentPhoto.Text(message.SentOrder, "id"),
        };
    }

    private static ServiceOrderSent? Read(byte[]? value)
    {
        if (value is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ServiceOrderSent>(value, IntegrationMessageRegistry.SerializerOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Una propiedad estructurada por argumento: la plantilla impone la firma.
#pragma warning disable S107
    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo dejar el acuse failed de {Topic}@{Offset} ({ErrorType}); la entrega va igual a la DLQ.")]
    private static partial void NotAcknowledged(ILogger logger, string topic, long offset, string errorType);
#pragma warning restore S107
}

/// <summary>La política de la shell aplicada a un fallo: si va a la DLQ, si es permanente y la cuenta siguiente.</summary>
internal sealed class DeadLetterPolicy(IMessageFailureClassifier classifier, IOptions<KafkaOptions> options)
{
    public (bool DeadLetter, bool Permanent, DeliveryAttempts Next) Decide(Exception error, DeliveryAttempts current)
    {
        ArgumentNullException.ThrowIfNull(error);
        var kind = classifier.Classify(error);
        var (decision, next) = ConsumerFailurePolicy.Decide(kind, current, asProbe: false, options.Value);
        return (decision != FailureDecision.Retry, kind == MessageFailureKind.Permanent, next);
    }
}
