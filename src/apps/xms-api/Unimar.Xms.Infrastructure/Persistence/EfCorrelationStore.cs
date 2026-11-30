using Microsoft.EntityFrameworkCore;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Infrastructure.Persistence;

/// <summary>Almacén de la correlación sobre EF Core; comparte el contexto (y la transacción) con el inbox y el outbox.</summary>
internal sealed class EfCorrelationStore(XmsDbContext db) : ICorrelationStore
{
    public Task<OrderCorrelation?> FindAsync(AdapterCode adapter, OrderId orderId, CancellationToken cancellationToken) =>
        db.Correlations.SingleOrDefaultAsync(c => c.Adapter == adapter && c.OrderId == orderId, cancellationToken);

    public void Add(OrderCorrelation correlation) => db.Correlations.Add(correlation);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
