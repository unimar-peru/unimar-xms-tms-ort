using Microsoft.EntityFrameworkCore;
using Unimar.Xms.Application.Correlation;

namespace Unimar.Xms.Infrastructure.Persistence;

/// <summary>La purga de retención sobre SQL Server (G-038): dos <c>DELETE</c> con filtro, sin cargar filas.</summary>
internal sealed class EfRetentionPurge(XmsDbContext db) : IRetentionPurge
{
    public async Task<RetentionResult> PurgeAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        // Primero los envíos (su última actividad es la recepción o una anulación posterior al corte), luego las anulaciones.
        var dispatches = await db.Dispatches
            .Where(d => d.ReceivedAt < cutoff && !db.Cancellations.Any(c => c.DispatchId == d.DispatchId && c.CreatedAt >= cutoff))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var cancellations = await db.Cancellations.Where(c => c.CreatedAt < cutoff).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return new RetentionResult(dispatches, cancellations);
    }
}
