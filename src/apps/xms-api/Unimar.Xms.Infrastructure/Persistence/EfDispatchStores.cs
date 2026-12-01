using Microsoft.EntityFrameworkCore;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Domain.Correlation;

namespace Unimar.Xms.Infrastructure.Persistence;

/// <summary>Los envíos recibidos sobre <c>[xms_correlation].[Dispatches]</c>.</summary>
internal sealed class EfDispatchStore(XmsDbContext db) : IDispatchStore
{
    public Task<DispatchRecord?> FindAsync(Guid dispatchId, CancellationToken cancellationToken) =>
        db.Dispatches.SingleOrDefaultAsync(d => d.DispatchId == dispatchId, cancellationToken);

    public void Add(DispatchRecord dispatch) => db.Dispatches.Add(dispatch);
}

/// <summary>Los resultados de anulación sobre <c>[xms_correlation].[Cancellations]</c>.</summary>
internal sealed class EfCancellationStore(XmsDbContext db) : ICancellationStore
{
    public Task<CancellationRecord?> FindAsync(string idempotencyKey, CancellationToken cancellationToken) =>
        db.Cancellations.AsNoTracking().SingleOrDefaultAsync(c => c.IdempotencyKey == idempotencyKey, cancellationToken);

    public void Add(CancellationRecord cancellation) => db.Cancellations.Add(cancellation);
}
