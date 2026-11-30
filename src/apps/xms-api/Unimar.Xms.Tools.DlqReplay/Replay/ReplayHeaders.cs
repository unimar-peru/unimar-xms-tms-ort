using System.Globalization;
using System.Text;

namespace Unimar.Xms.Tools.DlqReplay.Replay;

/// <summary>
/// Construye el mensaje que se republica. Conserva la clave y el cuerpo tal cual y TODAS las cabeceras del registro de la cola de
/// errores (<c>ce_*</c> de CloudEvents, <c>traceparent</c>, <c>baggage</c>, <c>unimar.transaction.id</c>...), en su orden y con sus
/// bytes. Quita solo las <c>unimar.dlq.*</c>, que describen el fallo y las pone la cola de errores, no la orden original. Añade
/// <c>xms-replay</c> con la ejecución y la hora.
/// </summary>
public static class ReplayHeaders
{
    /// <summary>Marca de repetición: ejecución, hora UTC y posición de origen en la cola de errores.</summary>
    public const string ReplayHeader = "xms-replay";

    /// <summary>Prefijo de las cabeceras que la cola de errores añade para describir el fallo.</summary>
    public const string DeadLetterPrefix = "unimar.dlq.";

    private const string BaggageHeader = "baggage";
    private const string TransactionHeader = "unimar.transaction.id";
    private const string TransactionBaggageKey = TransactionHeader + "=";

    /// <summary>El mensaje a republicar para este registro de la cola de errores.</summary>
    public static ReplayMessage Build(DeadLetter letter, ReplayRun run)
    {
        ArgumentNullException.ThrowIfNull(letter);
        ArgumentNullException.ThrowIfNull(run);
        var headers = letter.Headers
            .Where(h => !h.Name.StartsWith(DeadLetterPrefix, StringComparison.Ordinal))
            .Append(new MessageHeader(ReplayHeader, Encoding.UTF8.GetBytes(Stamp(letter, run))))
            .ToList();
        return new ReplayMessage(letter.Key!, letter.Value, headers);
    }

    /// <summary>El valor de <c>xms-replay</c>: <c>run=&lt;id&gt;;at=&lt;UTC&gt;;dlq=&lt;topic&gt;[&lt;partición&gt;]@&lt;offset&gt;</c>.</summary>
    public static string Stamp(DeadLetter letter, ReplayRun run)
    {
        ArgumentNullException.ThrowIfNull(letter);
        ArgumentNullException.ThrowIfNull(run);
        var at = run.Clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        return string.Create(CultureInfo.InvariantCulture, $"run={run.Id};at={at};dlq={letter.Topic}[{letter.Partition}]@{letter.Offset}");
    }

    /// <summary>
    /// El localizador de la transacción (<c>transactionId</c>) del mensaje, de la cabecera propia o del <c>baggage</c> W3C; <c>null</c>
    /// si no hay. Solo para el registro.
    /// </summary>
    public static string? TransactionId(DeadLetter letter)
    {
        ArgumentNullException.ThrowIfNull(letter);
        var own = letter.HeaderText(TransactionHeader);
        if (!string.IsNullOrWhiteSpace(own))
        {
            return own;
        }

        var baggage = letter.HeaderText(BaggageHeader);
        return baggage?.Split(',')
            .Select(member => member.Split(';', 2)[0].Trim())
            .Where(pair => pair.StartsWith(TransactionBaggageKey, StringComparison.Ordinal))
            .Select(pair => Uri.UnescapeDataString(pair[TransactionBaggageKey.Length..]))
            .FirstOrDefault();
    }
}
