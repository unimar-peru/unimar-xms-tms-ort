using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Application.Correlation;

/// <summary>Una orden «en curso» (<c>Received</c>) que lleva más del umbral sin resultado.</summary>
/// <param name="Adapter">Adaptador.</param>
/// <param name="OrderId">Id de la orden en SIL.</param>
/// <param name="TransactionId">Localizador de la versión en curso.</param>
/// <param name="Version">Versión en curso.</param>
/// <param name="Since">Última modificación de la correlación (desde cuándo está en curso).</param>
public sealed record StaleOrder(AdapterCode Adapter, OrderId OrderId, TransactionId TransactionId, OrderVersion Version, DateTimeOffset Since);

/// <summary>Qué buscar: las órdenes en curso del adaptador con más de <paramref name="MaxAge"/> sin resultado, hasta <paramref name="Limit"/>.</summary>
/// <param name="Adapter">Adaptador.</param>
/// <param name="MaxAge">Antigüedad máxima; el lector la mide con su reloj.</param>
/// <param name="Limit">Tope de órdenes que se traen.</param>
public sealed record StaleOrderQuery(AdapterCode Adapter, TimeSpan MaxAge, int Limit);

/// <summary>Resultado de una consulta de órdenes huérfanas: el total y, como mucho, el tope pedido, de las más antiguas.</summary>
/// <param name="Total">Cuántas órdenes superan el umbral (sin tope).</param>
/// <param name="Orders">Las más antiguas, hasta el tope.</param>
public sealed record StaleOrderPage(int Total, IReadOnlyList<StaleOrder> Orders)
{
    /// <summary>Ninguna orden huérfana.</summary>
    public static StaleOrderPage Empty { get; } = new(0, []);
}

/// <summary>
/// Puerto de lectura de órdenes huérfanas (D-028). Solo lee: no toma bloqueos ni cambia nada, y no retiene conexión entre
/// consultas.
/// </summary>
public interface IStaleOrderReader
{
    /// <summary>Las órdenes en curso que cumplen la consulta, las más antiguas primero, y el total sin tope.</summary>
    Task<StaleOrderPage> FindAsync(StaleOrderQuery query, CancellationToken cancellationToken);
}

/// <summary>
/// Estado en memoria del vigilante: cuántas órdenes huérfanas ve cada adaptador (lo que lee el indicador
/// <c>xms.orders.stale</c>) y cuáles ya se avisaron en el registro, para no repetir la misma advertencia en cada pasada. Lo que
/// deja de estar huérfano sale del conjunto y, si vuelve a quedarlo, se avisa otra vez.
/// </summary>
public sealed class StaleOrderMonitor
{
    private readonly object _gate = new();
    private readonly Dictionary<AdapterCode, int> _totals = [];
    private readonly Dictionary<AdapterCode, HashSet<(OrderId Order, OrderVersion Version)>> _reported = [];

    /// <summary>Crea el monitor y publica su indicador en el medidor de XMS.</summary>
    public StaleOrderMonitor() => XmsTelemetry.ObserveStaleOrders(Observe);

    /// <summary>Total vigente de un adaptador (0 si nunca se midió).</summary>
    public int TotalOf(AdapterCode adapter)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        lock (_gate)
        {
            return _totals.GetValueOrDefault(adapter);
        }
    }

    /// <summary>Registra la pasada y devuelve las órdenes que no se habían avisado todavía.</summary>
    public IReadOnlyList<StaleOrder> Update(AdapterCode adapter, StaleOrderPage page)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        ArgumentNullException.ThrowIfNull(page);
        lock (_gate)
        {
            _totals[adapter] = page.Total;
            var current = page.Orders.Select(order => (order.OrderId, order.Version)).ToHashSet();
            var previous = _reported.GetValueOrDefault(adapter) ?? [];
            _reported[adapter] = current;
            return [.. page.Orders.Where(order => !previous.Contains((order.OrderId, order.Version)))];
        }
    }

    private IEnumerable<Measurement<int>> Observe()
    {
        lock (_gate)
        {
            return [.. _totals.Select(pair => new Measurement<int>(pair.Value, AdapterAttributes.Tags(pair.Key)))];
        }
    }
}

/// <summary>
/// Una pasada del vigilante para un adaptador (D-028): busca las órdenes <c>Received</c> más viejas que el límite de la consulta,
/// deja el total en el indicador y avisa en el registro, con el <c>transactionId</c>, de las que aún no se habían avisado. Solo
/// detecta: NO reprocesa ni cambia la correlación (reprocesar es decisión de operación; ver el runbook, procedimiento 4.5).
/// </summary>
public sealed class StaleOrderSweeper(IStaleOrderReader reader, StaleOrderMonitor monitor, ILogger<StaleOrderSweeper> logger)
{
    /// <summary>Hace la pasada y devuelve cuántas órdenes huérfanas hay (sin tope).</summary>
    public async Task<int> SweepAsync(StaleOrderQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var page = await reader.FindAsync(query, cancellationToken).ConfigureAwait(false);
        foreach (var order in monitor.Update(query.Adapter, page))
        {
            using var scope = logger.BeginScope(AdapterAttributes.LogScope(query.Adapter, order.TransactionId));
            logger.LogWarning(
                "La orden {OrderId} (versión {Version}, transactionId {TransactionId}) está en curso sin resultado desde {Since:O} en {Adapter}: no se reprocesa sola, ver el runbook 4.5.",
                order.OrderId, order.Version, order.TransactionId, order.Since, query.Adapter);
        }

        return page.Total;
    }
}
