using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Messaging;
using Unimar.Xms.Application.Observability;

namespace Unimar.Xms.Infrastructure.Messaging;

/// <summary>Reglas de entrada del consumo: qué contratos conoce cada grupo y qué ámbito de log lleva el mensaje.</summary>
internal sealed class ConsumptionGuard(KafkaSubscriptionRegistry subscriptions, ILogger<ConsumptionGuard> logger)
{
    /// <summary>
    /// Si el grupo consume el contrato. Un <c>ce_type</c> que el grupo no consume se IGNORA y se confirma (ADR-0249 D6): el
    /// bloque de mensajería lo trataría como permanente y lo mandaría a la DLQ.
    /// </summary>
    public bool Consumes(string group, string? contract)
    {
        if (contract is null || subscriptions.Find(group, contract) is not null)
        {
            return true;
        }

        logger.LogInformation("El grupo {Group} ignora el contrato {Contract}: no es suyo (ADR-0249 D6).", group, contract);
        return false;
    }

    /// <summary>Ámbito de log con los atributos del adaptador y el localizador.</summary>
    public IDisposable? BeginScope(Unimar.Xms.Domain.Adapters.AdapterCode code, Unimar.Xms.Domain.Common.TransactionId? transaction) =>
        transaction is null ? null : logger.BeginScope(AdapterAttributes.LogScope(code, transaction));
}

/// <summary>
/// Decorador del procesador de registros del bloque de mensajería (D-008, D-009): deriva el adaptador del grupo de consumo,
/// adopta el localizador de las cabeceras y los deja en el ámbito del mensaje para que el manejador los lea; ignora los
/// contratos ajenos. El inbox, el reintento en sitio y la DLQ siguen siendo del bloque.
/// </summary>
internal sealed class AdapterGroupRecordProcessor(
    IKafkaRecordProcessor inner,
    ConsumptionGuard guard,
    IConsumptionScope scope) : IKafkaRecordProcessor
{
    public async Task<bool> ProcessAsync(string group, ConsumeResult<string, byte[]> record, int attempt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        // D-011: la proyección de lugares de MDM no es de un adaptador: sin ámbito de adaptador ni localizador, directo al bloque.
        if (XmsMessaging.IsLocationGroup(group))
        {
            var type = CloudEventEnvelope.Read(record.Message.Headers, CloudEventEnvelope.TypeHeader);
            return (type is null || string.Equals(type, Application.Homologation.MdmPartyStateContract.EventType, StringComparison.Ordinal))
                && await inner.ProcessAsync(group, record, attempt, cancellationToken).ConfigureAwait(false);
        }

        var adapter = AdapterNaming.CodeOfGroup(group);
        if (adapter.IsFailure)
        {
            throw new KafkaPermanentMessageException($"El grupo «{group}» no deriva de un código de adaptador.");
        }

        var headers = record.Message.Headers;
        if (!guard.Consumes(group, CloudEventEnvelope.Read(headers, CloudEventEnvelope.TypeHeader)))
        {
            return false;
        }

        var transaction = TransactionHeaders.Read(headers);
        using var frame = scope.Enter(adapter.Value, transaction);
        using var logScope = guard.BeginScope(adapter.Value, transaction);
        return await inner.ProcessAsync(group, record, attempt, cancellationToken).ConfigureAwait(false);
    }
}
