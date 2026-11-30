namespace Unimar.Xms.Tools.DlqReplay.Replay;

/// <summary>Lee la cola de errores de un adaptador, en orden, partición por partición.</summary>
public interface IDeadLetterSource
{
    /// <summary>Los mensajes del topic dentro del rango, hasta el final que había al empezar, sin tocarlo ni confirmar posiciones.</summary>
    IEnumerable<DeadLetter> Read(string topic, OffsetRange range, CancellationToken cancellationToken);
}

/// <summary>Publica un mensaje y espera la confirmación del bróker antes de volver (así el orden por clave se conserva).</summary>
public interface IReplayPublisher
{
    /// <summary>Publica; lanza <see cref="ReplayPublishException"/> si el bróker no lo confirma.</summary>
    Task<DeliveryRecord> PublishAsync(string topic, ReplayMessage message, CancellationToken cancellationToken);
}

/// <summary>El bróker no confirmó una publicación: la ejecución se detiene en ese mensaje.</summary>
public sealed class ReplayPublishException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Una línea del registro: un mensaje repetido (o que se repetiría en simulacro).</summary>
/// <param name="Mode"><c>republicado</c> o <c>simulado</c>.</param>
/// <param name="OrderId">Id de la orden (clave).</param>
/// <param name="ErpCode"><c>erpCodigo</c> de la orden, si el cuerpo lo trae.</param>
/// <param name="TransactionId">Localizador de la transacción, si el mensaje lo trae.</param>
/// <param name="Source">De dónde se leyó, en la cola de errores.</param>
/// <param name="Destination">Dónde quedó, si se publicó.</param>
public sealed record ReplayEntry(string Mode, string OrderId, string? ErpCode, string? TransactionId, DeliveryRecord Source, DeliveryRecord? Destination);

/// <summary>Registro de lo repetido; no lleva cuerpos ni datos personales ni secretos.</summary>
public interface IReplayLog
{
    /// <summary>Anota un mensaje repetido.</summary>
    void Replayed(string runId, ReplayEntry entry);
}

/// <summary>El resultado de una ejecución.</summary>
public sealed record ReplaySummary(
    bool Executed,
    int Read,
    int Replayed,
    IReadOnlyDictionary<SkipReason, int> Skipped,
    bool LimitReached,
    string? Failure)
{
    /// <summary>Cuántos mensajes se omitieron, por cualquier motivo.</summary>
    public int SkippedTotal => Skipped.Values.Sum();

    /// <summary>Si se publicó todo lo decidido sin fallo.</summary>
    public bool Succeeded => Failure is null;
}

/// <summary>
/// Caso de uso: leer la cola de errores, decidir con <see cref="ReplayPlanner"/>, y (solo con ejecución explícita) republicar cada
/// mensaje elegido con la misma clave y todas sus cabeceras. Nunca modifica ni borra la cola de errores. Para ante el primer
/// fallo de publicación: seguir saltándose un mensaje rompería el orden por orden.
/// </summary>
public sealed class ReplayRunner(IDeadLetterSource source, IReplayPublisher publisher, IReplayLog log)
{
    /// <summary>Ejecuta (o simula) la repetición.</summary>
    public async Task<ReplaySummary> RunAsync(ReplayOptions options, ReplayRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(run);
        var tally = new Tally();
        var topic = Application.Adapters.AdapterNaming.DeadLetterTopic(options.Adapter);
        foreach (var letter in source.Read(topic, options.Filter.Range, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            tally.Read++;
            var decision = ReplayPlanner.Decide(letter, options.Filter);
            if (!decision.Replay)
            {
                tally.Skip(decision.Reason!.Value);
                continue;
            }

            if (!await TryReplayAsync(new Candidate(letter, decision), new Step(options, run, tally), cancellationToken).ConfigureAwait(false))
            {
                break;
            }

            if (tally.Replayed >= options.Limit)
            {
                tally.LimitReached = true;
                break;
            }
        }

        return tally.ToSummary(options.Execute);
    }

    private async Task<bool> TryReplayAsync(Candidate candidate, Step step, CancellationToken cancellationToken)
    {
        var (letter, decision) = (candidate.Letter, candidate.Decision);
        DeliveryRecord? delivered = null;
        if (step.Options.Execute)
        {
            try
            {
                var message = ReplayHeaders.Build(letter, step.Run);
                delivered = await publisher.PublishAsync(decision.Destination!, message, cancellationToken).ConfigureAwait(false);
            }
            catch (ReplayPublishException error)
            {
                step.Tally.Failure = $"No se pudo publicar la orden {Sanitizer.Clean(decision.OrderId)} (cola de errores {letter.Partition}@{letter.Offset}): {error.Message}";
                return false;
            }
        }

        step.Tally.Replayed++;
        var entry = new ReplayEntry(
            step.Options.Execute ? "republicado" : "simulado",
            Sanitizer.Clean(decision.OrderId),
            decision.ErpCode is null ? null : Sanitizer.Clean(decision.ErpCode),
            ReplayHeaders.TransactionId(letter) is { } transaction ? Sanitizer.Clean(transaction) : null,
            new DeliveryRecord(letter.Topic, letter.Partition, letter.Offset),
            delivered);
        log.Replayed(step.Run.Id, entry);
        return true;
    }

    private sealed record Candidate(DeadLetter Letter, ReplayDecision Decision);

    private sealed record Step(ReplayOptions Options, ReplayRun Run, Tally Tally);

    private sealed class Tally
    {
        private readonly Dictionary<SkipReason, int> _skipped = [];

        public int Read { get; set; }

        public int Replayed { get; set; }

        public bool LimitReached { get; set; }

        public string? Failure { get; set; }

        public void Skip(SkipReason reason) => _skipped[reason] = _skipped.GetValueOrDefault(reason) + 1;

        public ReplaySummary ToSummary(bool executed) => new(executed, Read, Replayed, new Dictionary<SkipReason, int>(_skipped), LimitReached, Failure);
    }
}

/// <summary>Limpia lo que viene de un mensaje antes de escribirlo en un registro: sin saltos de línea ni controles, y acotado.</summary>
public static class Sanitizer
{
    private const int MaxLength = 64;

    /// <summary>El texto sin caracteres de control y de a lo sumo 64 caracteres.</summary>
    public static string Clean(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var cleaned = new string([.. value.Where(c => !char.IsControl(c))]);
        return cleaned.Length <= MaxLength ? cleaned : cleaned[..MaxLength];
    }
}
