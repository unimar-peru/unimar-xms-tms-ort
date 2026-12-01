using System.Globalization;
using Confluent.Kafka;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Infrastructure.Messaging;

/// <summary>
/// Propagación del localizador de transacción por cabeceras (RF-XMS-015, ADR-0096 §2.1.5): W3C Trace Context lo pone el
/// bloque de mensajería; aquí se lee y se escribe el <b>Baggage</b> W3C <c>unimar.transaction.id</c>. Un localizador válido
/// se adopta y nunca se regenera.
/// </summary>
internal static class TransactionHeaders
{
    private const string BaggageHeader = "baggage";

    /// <summary>El localizador de las cabeceras de entrada: baggage W3C o cabecera propia; <c>null</c> si no hay uno válido.</summary>
    public static TransactionId? Read(Headers? headers)
    {
        var candidate = FromBaggage(CloudEventEnvelope.Read(headers, BaggageHeader))
            ?? CloudEventEnvelope.Read(headers, AdapterAttributes.TransactionId);
        var parsed = TransactionId.Create(candidate);
        return parsed.IsSuccess ? parsed.Value : null;
    }

    /// <summary>Añade a las cabeceras del mensaje de salida el baggage y los atributos del adaptador.</summary>
    public static string Write(string? headersJson, AcknowledgementTrace trace)
    {
        ArgumentNullException.ThrowIfNull(trace);
        var (transaction, adapter) = (trace.Transaction.Value, trace.Adapter.ToString());
        var headers = new Dictionary<string, string>(CloudEventEnvelope.Deserialize(headersJson), StringComparer.Ordinal)
        {
            [BaggageHeader] = string.Create(
                CultureInfo.InvariantCulture,
                $"{AdapterAttributes.TransactionId}={Uri.EscapeDataString(transaction)},{AdapterAttributes.Code}={Uri.EscapeDataString(adapter)}"),
            [AdapterAttributes.TransactionId] = transaction,
            [AdapterAttributes.Code] = adapter,
            [AdapterAttributes.Family] = trace.Adapter.FamilyGroup,
            [AdapterAttributes.System] = trace.Adapter.System,
        };
        return CloudEventEnvelope.Serialize(headers);
    }

    private static string? FromBaggage(string? baggage)
    {
        if (string.IsNullOrWhiteSpace(baggage))
        {
            return null;
        }

        foreach (var member in baggage.Split(','))
        {
            var pair = member.Split(';', 2)[0].Split('=', 2);
            if (pair.Length == 2 && pair[0].Trim() == AdapterAttributes.TransactionId)
            {
                return Uri.UnescapeDataString(pair[1].Trim());
            }
        }

        return null;
    }
}
