namespace Unimar.Xms.Application.Health;

/// <summary>
/// Una dependencia de la que depende que ESTA réplica pueda trabajar (la base de XMS, el bróker). Es de disponibilidad, no de vida:
/// no comprueba a terceros (LOGAWARE tiene su circuit breaker) ni el estado del líder (un standby sin candado sigue «ready»).
/// </summary>
public interface IReadinessProbe
{
    /// <summary>Nombre estable de la dependencia (<c>sql</c>, <c>kafka</c>); es lo único que sale en el 503, sin detalle.</summary>
    string Name { get; }

    /// <summary>Si la dependencia responde ahora, dentro de su plazo; una dependencia no configurada se da por lista.</summary>
    Task<bool> IsReadyAsync(CancellationToken cancellationToken);
}

/// <summary>El veredicto de disponibilidad: lista, o las dependencias que fallan (solo sus nombres).</summary>
/// <param name="Failing">Nombres de las dependencias que no responden; vacío si está lista.</param>
public sealed record ReadinessVerdict(IReadOnlyList<string> Failing)
{
    /// <summary>Si todas las dependencias responden.</summary>
    public bool IsReady => Failing.Count == 0;
}

/// <summary>
/// Ejecuta las sondas en paralelo con un tope de tiempo total: una sonda que falla, lanza o no responde a tiempo cuenta como caída. Sin
/// sondas (host sin base) está lista: solo expone vida.
/// </summary>
public sealed class ReadinessChecker(IEnumerable<IReadinessProbe> probes, TimeSpan? timeout = null)
{
    /// <summary>Tope total de la comprobación: más allá de esto el orquestador ya habría dado por muerta la sonda.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    private readonly IReadOnlyList<IReadinessProbe> _probes = [.. probes];
    private readonly TimeSpan _timeout = timeout ?? DefaultTimeout;

    /// <summary>Comprueba todas las dependencias.</summary>
    public async Task<ReadinessVerdict> CheckAsync(CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_timeout);
        var results = await Task.WhenAll(_probes.Select(probe => RunAsync(probe, limit.Token))).ConfigureAwait(false);
        return new ReadinessVerdict([.. results.Where(result => !result.Ready).Select(result => result.Name)]);
    }

    private static async Task<(string Name, bool Ready)> RunAsync(IReadinessProbe probe, CancellationToken cancellationToken)
    {
        try
        {
            return (probe.Name, await probe.IsReadyAsync(cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (Exception)
        {
            // Lanzar, vencer el plazo o ser cancelada es lo mismo para la sonda: la dependencia no responde. El detalle no sale en el 503.
            return (probe.Name, false);
        }
    }
}
