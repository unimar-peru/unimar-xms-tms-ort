namespace Unimar.Xms.Application.Resilience;

/// <summary>
/// Cupo de llamadas al tercero por ventana (<c>Quota</c>): cuántas acepta y en cuánto tiempo. Cada tercero tiene el suyo, así que aquí no hay valores por
/// omisión: los pone la configuración de cada adaptador.
/// </summary>
public sealed class CallQuotaOptions
{
    /// <summary>Llamadas que caben en cualquier ventana de <see cref="Window"/>.</summary>
    public required int Limit { get; set; }

    /// <summary>La ventana, deslizante: se mira hacia atrás desde cada llamada, no por hora de reloj.</summary>
    public required TimeSpan Window { get; set; }

    /// <summary>Cuánto se cierra el cupo cuando el tercero responde 429 sin <c>Retry-After</c>.</summary>
    public required TimeSpan PauseWithoutRetryAfter { get; set; }

    /// <summary>Los problemas de configuración, con la clave afectada; vacío si es válida.</summary>
    /// <param name="callsPerOrder">Llamadas que puede hacer una orden: si no caben en el cupo, ninguna orden saldría nunca.</param>
    public IReadOnlyList<string> Problems(int callsPerOrder)
    {
        var problems = new List<string>();
        if (Limit < callsPerOrder)
        {
            problems.Add($"Quota:Limit debe ser de al menos {callsPerOrder}: es lo que puede necesitar una sola orden.");
        }

        if (Window < TimeSpan.FromSeconds(1) || Window > TimeSpan.FromDays(1))
        {
            problems.Add("Quota:Window debe estar entre un segundo y un día.");
        }

        if (PauseWithoutRetryAfter <= TimeSpan.Zero || PauseWithoutRetryAfter > Window)
        {
            problems.Add("Quota:PauseWithoutRetryAfter debe ser mayor que cero y no pasar de Quota:Window.");
        }

        return problems;
    }
}

/// <summary>No queda cupo de llamadas al tercero: la llamada no se hizo. No es una caída del tercero ni cuenta para su circuito.</summary>
public sealed class CallQuotaExhaustedException(TimeSpan retryIn)
    : Exception($"Se alcanzó el límite de llamadas al tercero; hay cupo otra vez en {Math.Ceiling(retryIn.TotalSeconds):0} s.")
{
    /// <summary>Cuánto falta para que quepa otra llamada.</summary>
    public TimeSpan RetryIn => retryIn;

    /// <summary>La excepción de cupo que hay en la cadena de <paramref name="error"/>, o <c>null</c>.</summary>
    public static CallQuotaExhaustedException? In(Exception? error)
    {
        while (error is not null and not CallQuotaExhaustedException)
        {
            error = error.InnerException;
        }

        return error as CallQuotaExhaustedException;
    }
}

/// <summary>Cómo llama un adaptador a su tercero.</summary>
/// <param name="PerOrder">Llamadas que puede hacer una orden.</param>
/// <param name="Delay">Lo más que tarda en salir una llamada ya contada. Se suma a la ventana: el tercero cuenta cuando le llega.</param>
public sealed record CallProfile(int PerOrder, TimeSpan Delay);

/// <summary>
/// Cupo de llamadas a un tercero en una ventana DESLIZANTE: guarda el instante de cada llamada y solo deja pasar otra si en la ventana que
/// termina ahora hay menos del límite. Así ninguna ventana lo supera; un cubo de fichas con la ráfaga y la reposición del límite dejaría pasar el doble
/// en una ventana, y con media ráfaga las primeras órdenes esperarían. Nunca duerme: dice cuánto falta y quien consume decide esperar
/// (<see cref="WaitForOrder"/>). La cuenta vive en memoria del proceso y se pierde al reiniciar.
/// </summary>
/// <param name="options">Límite y ventana, ya validados.</param>
/// <param name="calls">Cómo llama el adaptador.</param>
/// <param name="time">Reloj.</param>
public sealed class CallQuota(CallQuotaOptions options, CallProfile calls, TimeProvider time)
{
    private readonly object _gate = new();
    private readonly long _origin = time.GetTimestamp();
    private readonly TimeSpan _countedFor = options.Window + calls.Delay;
    private readonly List<TimeSpan> _calls = [];
    private TimeSpan _closedUntil = TimeSpan.Zero;

    /// <summary>Llamadas que caben en la ventana.</summary>
    public int Limit => options.Limit;

    /// <summary>La ventana configurada.</summary>
    public TimeSpan Window => options.Window;

    /// <summary>
    /// Cupo que debe haber libre para empezar una orden: todas las llamadas que puede hacer, para que no se quede a medias. De paso, las que una
    /// orden no usa quedan para las anulaciones.
    /// </summary>
    public int CallsPerOrder => calls.PerOrder;

    /// <summary>Llamadas contadas en la ventana que termina ahora.</summary>
    public int Used
    {
        get
        {
            lock (_gate)
            {
                Forget(Now());
                return _calls.Count;
            }
        }
    }

    /// <summary>Cuánto falta para que quepa una orden entera; cero si cabe ya.</summary>
    public TimeSpan WaitForOrder()
    {
        lock (_gate)
        {
            return WaitFor(CallsPerOrder, Now());
        }
    }

    /// <summary>Cuenta una llamada que está por salir y devuelve su instante.</summary>
    /// <exception cref="CallQuotaExhaustedException">No cabe: la llamada no debe hacerse.</exception>
    public TimeSpan Take()
    {
        lock (_gate)
        {
            var now = Now();
            var wait = WaitFor(1, now);
            if (wait > TimeSpan.Zero)
            {
                throw new CallQuotaExhaustedException(wait);
            }

            _calls.Add(now);
            return now;
        }
    }

    /// <summary>Descuenta una llamada contada que al final no salió.</summary>
    public void Return(TimeSpan call)
    {
        lock (_gate)
        {
            _calls.Remove(call);
        }
    }

    /// <summary>
    /// El tercero dijo que no acepta más (429): nada sale hasta que pase <paramref name="retryAfter"/> o, si no lo dijo,
    /// <see cref="CallQuotaOptions.PauseWithoutRetryAfter"/>. Nunca más que la ventana.
    /// </summary>
    public void Close(TimeSpan? retryAfter)
    {
        var pause = retryAfter ?? options.PauseWithoutRetryAfter;
        lock (_gate)
        {
            var until = Now() + (pause < _countedFor ? pause : _countedFor);
            _closedUntil = until > _closedUntil ? until : _closedUntil;
        }
    }

    private TimeSpan Now() => time.GetElapsedTime(_origin);

    private TimeSpan WaitFor(int wanted, TimeSpan now)
    {
        Forget(now);
        var excess = _calls.Count + wanted - Limit;
        var free = excess > 0 ? _calls[Math.Min(excess, _calls.Count) - 1] + _countedFor : now;
        var ready = free > _closedUntil ? free : _closedUntil;
        return ready > now ? ready - now : TimeSpan.Zero;
    }

    private void Forget(TimeSpan now)
    {
        var expired = 0;
        while (expired < _calls.Count && _calls[expired] + _countedFor <= now)
        {
            expired++;
        }

        _calls.RemoveRange(0, expired);
    }
}
