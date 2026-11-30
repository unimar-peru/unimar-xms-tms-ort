using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Pipeline;

/// <summary>
/// Tope de tiempo total de una orden en el adaptador (D-035). Una orden hace varias llamadas al tercero y cada una tiene su plazo
/// (D-033, <c>CallTimeout</c>): sin un tope común, el peor caso sería el producto de los máximos y el manejador del consumidor
/// (D-034) vencería a mitad de la orden. El tope liga un <see cref="CancellationToken"/> al de la orden; al vencer, la orden falla
/// como indisponibilidad reintentable (<see cref="ProviderUnavailableException"/>, igual que el resto de fallos del limitador y de
/// HTTP): el manejador termina limpio, no deja la reserva «en curso» huérfana más allá de lo que ya cubren la reentrega que la
/// retoma (D-027) y el vigilante (D-028), y el reintento en sitio (D-008) repite una llamada idempotente por <c>erpCodigo</c>.
/// Una cancelación pedida desde fuera (cierre del host o plazo del manejador) NO se convierte: sigue siendo cancelación.
/// </summary>
public sealed class OrderDeadline(AdapterCode adapter, TimeSpan timeout, TimeProvider time)
{
    /// <summary>El tope de tiempo de la orden.</summary>
    public TimeSpan Timeout => timeout;

    /// <summary>Ejecuta <paramref name="work"/> con un token que vence a los <see cref="Timeout"/> (según el reloj inyectado).</summary>
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        using var limit = new CancellationTokenSource(timeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            return await work(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException error) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new ProviderUnavailableException(adapter, error);
        }
    }
}
