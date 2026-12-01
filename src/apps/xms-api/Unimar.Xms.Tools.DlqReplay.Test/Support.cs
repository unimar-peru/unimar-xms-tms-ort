using System.Text;
using Unimar.Xms.Tools.DlqReplay.Replay;

namespace Unimar.Xms.Tools.DlqReplay.Test;

/// <summary>Reloj fijo para que la marca <c>xms-replay</c> sea comprobable.</summary>
internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>Mensajes de la cola de errores como los deja el bloque de mensajería.</summary>
internal static class Letters
{
    public static readonly DateTimeOffset Noon = new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);

    public static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>Un <c>ServiceOrderSent</c> mínimo (D-055): en estas pruebas el expediente (la clave) y la orden comparten id.</summary>
    public static string Body(string order, long version = 1, string? erp = "ERP-1") =>
        erp is null
            ? $$$"""{"job":{"id":"{{{order}}}"},"sentRequest":{"version":{{{version}}}},"sentOrder":{"id":"{{{order}}}"}}"""
            : $$$"""{"job":{"id":"{{{order}}}"},"sentRequest":{"version":{{{version}}}},"sentOrder":{"id":"{{{order}}}","code":"{{{erp}}}"}}""";

#pragma warning disable S107 // Fábrica de pruebas: cada parámetro tiene un valor por omisión.
    public static DeadLetter Valid(string order = "ORD-1", long offset = 0, string? erp = "ERP-1", long version = 1) => new(
        "dlq.xms-lgw-ort-06",
        0,
        offset,
        Noon,
        Bytes(order),
        Bytes(Body(order, version, erp)),
        [
            new MessageHeader("ce_specversion", Bytes("1.0")),
            new MessageHeader("ce_id", Bytes("11111111-1111-1111-1111-111111111111")),
            new MessageHeader("ce_type", Bytes("sil.job.service-order-sent")),
            new MessageHeader("traceparent", Bytes("00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01")),
            new MessageHeader("baggage", Bytes("unimar.transaction.id=TX-2026-AAAA0001")),
            new MessageHeader("unimar.dlq.group", Bytes("xms-lgw-ort-06")),
            new MessageHeader("unimar.dlq.attempts", Bytes("4")),
            new MessageHeader(ReplayPlanner.SourceTopicHeader, Bytes("sil.job.event")),
            new MessageHeader("bin", [0xFF, 0x00, 0xFE]),
        ]);

#pragma warning restore S107

    public static DeadLetter With(this DeadLetter letter, Func<DeadLetter, DeadLetter> change) => change(letter);

    public static DeadLetter WithoutHeader(this DeadLetter letter, string name) =>
        letter with { Headers = [.. letter.Headers.Where(h => h.Name != name)] };
}

/// <summary>Fuente en memoria: entrega los mensajes en orden y cuenta cuántos se leyeron.</summary>
internal sealed class FakeSource(params DeadLetter[] letters) : IDeadLetterSource
{
    public int Delivered { get; private set; }

    public string? Topic { get; private set; }

    public OffsetRange? Range { get; private set; }

    public IEnumerable<DeadLetter> Read(string topic, OffsetRange range, CancellationToken cancellationToken)
    {
        Topic = topic;
        Range = range;
        foreach (var letter in letters)
        {
            Delivered++;
            yield return letter;
        }
    }
}

/// <summary>Publicador en memoria; puede fallar a partir del mensaje n.</summary>
internal sealed class FakePublisher(int? failAt = null) : IReplayPublisher
{
    public List<(string Topic, ReplayMessage Message)> Published { get; } = [];

    public Task<DeliveryRecord> PublishAsync(string topic, ReplayMessage message, CancellationToken cancellationToken)
    {
        if (failAt is { } at && Published.Count >= at)
        {
            throw new ReplayPublishException("sin confirmación");
        }

        Published.Add((topic, message));
        return Task.FromResult(new DeliveryRecord(topic, 2, 100 + Published.Count));
    }
}

/// <summary>Registro en memoria.</summary>
internal sealed class FakeLog : IReplayLog
{
    public List<ReplayEntry> Entries { get; } = [];

    public void Replayed(string runId, ReplayEntry entry) => Entries.Add(entry);
}
