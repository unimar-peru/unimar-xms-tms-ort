using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure.Homologation;

/// <summary>
/// Las tablas de equivalencia de XMS sobre SQL Server (D-011). Es de solo lectura y abre su propio ámbito por consulta: los
/// módulos de adaptador son singleton y el contexto es por ámbito, y la lectura no debe compartir la transacción del inbox.
/// Una consulta por lote, sin seguimiento de cambios (sin N+1).
/// </summary>
internal sealed class EfEquivalenceCatalog(IServiceScopeFactory scopes) : IEquivalenceCatalog
{
    public async Task<EquivalenceSet> ResolveAsync(AdapterCode adapter, IReadOnlyCollection<EquivalenceRequest> requests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        ArgumentNullException.ThrowIfNull(requests);
        var codes = requests.Select(r => r.SilCode).Distinct(StringComparer.Ordinal).ToList();
        var code = adapter.ToString();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<XmsDbContext>();
        var rows = await db.Equivalences.AsNoTracking()
            .Where(e => e.AdapterCode == code && e.Active && codes.Contains(e.SilCode))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var found = new Dictionary<EquivalenceRequest, Equivalence>();
        foreach (var request in requests)
        {
            var row = rows.FirstOrDefault(e => e.Kind == request.Kind.ToString() && string.Equals(e.SilCode, request.SilCode, StringComparison.Ordinal));
            if (row is not null)
            {
                found[request] = new Equivalence(row.SilCode, row.TargetCode, row.TargetName);
            }
        }

        return new EquivalenceSet(found);
    }
}

/// <summary>La proyección de lugares de MDM sobre SQL Server (D-011): lectura por lote, solo lo vigente, datos exactos.</summary>
internal sealed class EfLocationDirectory(IServiceScopeFactory scopes) : ILocationDirectory
{
    public async Task<IReadOnlyDictionary<string, LocationDetail>> ResolveAsync(IReadOnlyCollection<string> placeCodes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(placeCodes);
        var codes = placeCodes.Distinct(StringComparer.Ordinal).ToList();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<XmsDbContext>();
        var rows = await db.Locations.AsNoTracking()
            .Where(l => l.Active && codes.Contains(l.PlaceCode))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.ToDictionary(
            row => row.PlaceCode,
            row => new LocationDetail(row.PlaceCode, row.Name, row.Address, row.Ubigeo, row.Latitude, row.Longitude, row.ErpCode),
            StringComparer.Ordinal);
    }
}

/// <summary>
/// Escritura de la proyección de lugares de MDM (D-011, RV-SUITE-001 RS-13 de <c>unimar-scm</c>): crea o actualiza cada lugar por su código con
/// lo que publica MDM (nombre, dirección, UBIGEO, coordenadas y vigencia) y conserva el código ERP, que este topic no trae. Una lectura y una
/// escritura por mensaje; repetir el mensaje deja las mismas filas.
/// </summary>
internal sealed class EfLocationProjectionStore(XmsDbContext db, TimeProvider time) : ILocationProjectionStore
{
    public async Task UpsertAsync(IReadOnlyList<ProjectedLocation> locations, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(locations);
        var codes = locations.Select(l => l.Code).Distinct(StringComparer.Ordinal).ToList();
        var existing = await db.Locations.Where(l => codes.Contains(l.PlaceCode)).ToDictionaryAsync(l => l.PlaceCode, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);
        var now = time.GetUtcNow();
        foreach (var location in locations)
        {
            if (!existing.TryGetValue(location.Code, out var row))
            {
                row = new Persistence.Entities.LocationEntry { PlaceCode = location.Code };
                db.Locations.Add(row);
                existing[location.Code] = row;
            }

            row.Name = location.Name;
            row.Address = location.Address;
            row.Ubigeo = location.Ubigeo;
            row.Latitude = location.Latitude;
            row.Longitude = location.Longitude;
            row.Active = location.Active;
            row.UpdatedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        db.ChangeTracker.Clear();
    }
}
