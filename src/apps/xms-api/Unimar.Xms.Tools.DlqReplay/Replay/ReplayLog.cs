using System.Globalization;
using System.Text.Json;

namespace Unimar.Xms.Tools.DlqReplay.Replay;

/// <summary>
/// Registro de lo repetido: una línea legible por cada mensaje en la salida y, si se da un archivo, una línea JSON (JSONL) con los
/// mismos datos. Solo lleva identificadores (orden, <c>erpCodigo</c>, <c>transactionId</c>, posiciones): nunca el cuerpo ni datos personales.
/// </summary>
public sealed class ReplayLog(TextWriter output, TextWriter? file, TimeProvider clock) : IReplayLog
{
    /// <inheritdoc />
    public void Replayed(string runId, ReplayEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        output.WriteLine(Line(entry));
        if (file is null)
        {
            return;
        }

        file.WriteLine(JsonSerializer.Serialize(new
        {
            at = clock.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            runId,
            mode = entry.Mode,
            order = entry.OrderId,
            erpCodigo = entry.ErpCode,
            transactionId = entry.TransactionId,
            source = entry.Source,
            destination = entry.Destination,
        }));
        file.Flush();
    }

    private static string Line(ReplayEntry entry)
    {
        var destination = entry.Destination is { } d ? $" destino={d.Topic}[{d.Partition}]@{d.Offset}" : string.Empty;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"  {entry.Mode}: orden={entry.OrderId} erpCodigo={entry.ErpCode ?? "-"} transactionId={entry.TransactionId ?? "-"} dlq={entry.Source.Partition}@{entry.Source.Offset}{destination}");
    }
}
