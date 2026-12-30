namespace Unimar.Xms.Domain.Correlation;

/// <summary>
/// El resultado guardado de una anulación síncrona por su <c>Idempotency-Key</c> (ADR-0304 D8.5, D-058): repetir la petición con la misma
/// clave devuelve esto sin volver a llamar al tercero. Solo se guardan los resultados del tercero (aceptada o rechazada); una
/// indisponibilidad o un rechazo previo de XMS no se guarda y la petición se puede repetir.
/// </summary>
public sealed class CancellationRecord
{
    /// <summary>Largo máximo de la clave.</summary>
    public const int KeyMaxLength = 64;

    private CancellationRecord()
    {
    }

    /// <summary>La clave de idempotencia (el <c>ce_id</c> del envío, en formato «D»).</summary>
    public string IdempotencyKey { get; private set; } = string.Empty;

    /// <summary>Largo máximo del cliente llamador.</summary>
    public const int CallerMaxLength = 100;

    /// <summary>El cliente de servicio que pidió la anulación (<c>azp</c>, unimar_arch#ADR-0308 D5.5): la clave es suya.</summary>
    public string Caller { get; private set; } = string.Empty;

    /// <summary>El envío anulado.</summary>
    public Guid DispatchId { get; private set; }

    /// <summary>Si el tercero aceptó la anulación.</summary>
    public bool Accepted { get; private set; }

    /// <summary>La referencia del tercero (n.° de ORT), si la hay.</summary>
    public string? ExternalReference { get; private set; }

    /// <summary>Código de causa del rechazo.</summary>
    public string? ReasonCode { get; private set; }

    /// <summary>Motivo saneado del rechazo.</summary>
    public string? Reason { get; private set; }

    /// <summary>Momento del resultado.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Una anulación aceptada por el tercero.</summary>
    public static CancellationRecord AcceptedBy((string IdempotencyKey, Guid DispatchId, string Caller) of, string? externalReference, DateTimeOffset now) =>
        new() { IdempotencyKey = Key(of.IdempotencyKey), DispatchId = of.DispatchId, Caller = CallerOf(of.Caller), Accepted = true, ExternalReference = externalReference, CreatedAt = now };

    /// <summary>Una anulación rechazada por el tercero, con su causa saneada.</summary>
    public static CancellationRecord RejectedBy((string IdempotencyKey, Guid DispatchId, string Caller) of, (string Code, string Reason) cause, DateTimeOffset now) =>
        new() { IdempotencyKey = Key(of.IdempotencyKey), DispatchId = of.DispatchId, Caller = CallerOf(of.Caller), ReasonCode = cause.Code, Reason = cause.Reason, CreatedAt = now };

    /// <summary>Si la clave guardada es del mismo cliente; otro cliente con la misma clave es un conflicto (ADR-0308 D5.5).</summary>
    public bool BelongsTo(string caller) => string.Equals(Caller, caller, StringComparison.Ordinal);

    private static string CallerOf(string caller)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caller);
        return caller.Length <= CallerMaxLength ? caller : throw new ArgumentOutOfRangeException(nameof(caller), "El cliente excede 100 caracteres.");
    }

    private static string Key(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return key.Length <= KeyMaxLength ? key : throw new ArgumentOutOfRangeException(nameof(key), "La clave de idempotencia excede 64 caracteres.");
    }
}
