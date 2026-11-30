namespace Unimar.Xms.Simulators.Logaware;

/// <summary>Reloj manual para comprimir el tiempo en las pruebas: avanza solo cuando se le pide (el token de LO-01 dura 20 minutos).</summary>
public sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private long _ticks = start.UtcTicks;

    /// <summary>Adelanta el reloj.</summary>
    public void Advance(TimeSpan span) => Interlocked.Add(ref _ticks, span.Ticks);

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
}
