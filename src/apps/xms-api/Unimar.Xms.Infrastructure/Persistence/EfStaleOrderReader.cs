using Microsoft.EntityFrameworkCore;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Domain.Correlation;

namespace Unimar.Xms.Infrastructure.Persistence;

/// <summary>
/// Lector de órdenes huérfanas sobre EF Core (D-028): solo lectura, sin seguimiento de cambios ni transacción, con dos consultas
/// cortas que usan el índice filtrado de órdenes en curso. La conexión vuelve al pool al terminar cada una.
/// </summary>
internal sealed class EfStaleOrderReader(XmsDbContext db, TimeProvider time) : IStaleOrderReader
{
    public async Task<StaleOrderPage> FindAsync(StaleOrderQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var olderThan = time.GetUtcNow() - query.MaxAge;
        var stale = db.Correlations.AsNoTracking()
            .Where(c => c.Adapter == query.Adapter && c.Status == CorrelationStatus.Received && c.UpdatedAt < olderThan);
        var total = await stale.CountAsync(cancellationToken).ConfigureAwait(false);
        if (total == 0)
        {
            return StaleOrderPage.Empty;
        }

        var orders = await stale
            .OrderBy(c => c.UpdatedAt)
            .Take(query.Limit)
            .Select(c => new StaleOrder(c.Adapter, c.OrderId, c.TransactionId, c.LastVersion, c.UpdatedAt))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new StaleOrderPage(total, orders);
    }
}
