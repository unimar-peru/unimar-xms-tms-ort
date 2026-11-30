namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>
/// Reloj controlado de las pruebas del limitador: el tiempo solo avanza con <see cref="Advance"/>, y los temporizadores (los de
/// <see cref="Task.Delay(TimeSpan, TimeProvider, CancellationToken)"/>) se disparan en orden y a su hora exacta, así que quien despierta ve
/// <see cref="TimeProvider.GetTimestamp"/> igual a la hora a la que debía despertar.
/// </summary>
internal sealed class ControlledTimeProvider(DateTimeOffset start) : TimeProvider
{
    private readonly object _gate = new();
    private readonly List<Timer> _timers = [];
    private long _ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>Tiempo transcurrido desde el inicio.</summary>
    public TimeSpan Elapsed => TimeSpan.FromTicks(Interlocked.Read(ref _ticks));

    public override long GetTimestamp() => Interlocked.Read(ref _ticks);

    public override DateTimeOffset GetUtcNow() => start + Elapsed;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new Timer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>Adelanta el reloj, disparando los temporizadores que venzan en el camino.</summary>
    public void Advance(TimeSpan span)
    {
        var target = Interlocked.Read(ref _ticks) + span.Ticks;
        while (true)
        {
            Timer? next;
            lock (_gate)
            {
                next = _timers.Where(t => t.DueTicks <= target).OrderBy(t => t.DueTicks).FirstOrDefault();
                if (next is null)
                {
                    Interlocked.Exchange(ref _ticks, target);
                    return;
                }

                Interlocked.Exchange(ref _ticks, Math.Max(Interlocked.Read(ref _ticks), next.DueTicks));
                next.Fired();
            }

            next.Invoke();
        }
    }

    private sealed class Timer(ControlledTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private long _period;

        public long DueTicks { get; private set; } = long.MaxValue;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (owner._gate)
            {
                owner._timers.Remove(this);
                _period = period == Timeout.InfiniteTimeSpan ? 0 : period.Ticks;
                if (dueTime != Timeout.InfiniteTimeSpan)
                {
                    DueTicks = Interlocked.Read(ref owner._ticks) + dueTime.Ticks;
                    owner._timers.Add(this);
                }
            }

            return true;
        }

        // Llamado con el candado tomado: reprograma el periódico o lo retira.
        public void Fired()
        {
            owner._timers.Remove(this);
            if (_period > 0)
            {
                DueTicks += _period;
                owner._timers.Add(this);
            }
        }

        public void Invoke() => callback(state);

        public void Dispose()
        {
            lock (owner._gate)
            {
                owner._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
