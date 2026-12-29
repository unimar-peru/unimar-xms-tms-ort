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

/// <summary>
/// La proyección de lugares de MDM sobre SQL Server (D-011): dos lecturas por lote, datos exactos y la regla de <see cref="LocationMatcher"/>.
/// </summary>
internal sealed class EfLocationDirectory(IServiceScopeFactory scopes) : ILocationDirectory
{
    public async Task<IReadOnlyDictionary<LocationQuery, LocationMatch>> ResolveAsync(IReadOnlyCollection<LocationQuery> places, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(places);
        var codes = places.Select(p => p.Code).Distinct(StringComparer.Ordinal).ToList();
        var ids = places.Where(p => p.ReferenceId is not null).Select(p => p.ReferenceId!.Value).Distinct().ToList();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<XmsDbContext>();

        // El orden importa: la escritura confirma las dos tablas a la vez. Si llega un lugar entre las dos lecturas, la segunda ya ve de qué
        // empresa es; al revés, su dirección pasaría por la de un lugar sembrado a mano.
        var coded = await db.Locations.AsNoTracking()
            .Where(l => codes.Contains(l.PlaceCode))
            .ToDictionaryAsync(
                l => l.PlaceCode,
                l => new CodedLocation(l.Active, new LocationDetail(l.PlaceCode, l.Name, l.Address, l.Ubigeo, l.Latitude, l.Longitude, l.ErpCode)),
                StringComparer.Ordinal,
                cancellationToken)
            .ConfigureAwait(false);
        var referenced = await db.MdmLocations.AsNoTracking()
            .Where(l => ids.Contains(l.MdmReferenceId) || codes.Contains(l.PlaceCode))
            .Select(l => new ReferencedLocation(
                l.MdmReferenceId, l.OwnerReferenceId, l.Active, new LocationDetail(l.PlaceCode, l.Name, l.Address, l.Ubigeo, l.Latitude, l.Longitude, null)))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return places.Distinct().ToDictionary(place => place, place => LocationMatcher.Match(place, referenced, coded.GetValueOrDefault(place.Code)));
    }
}

/// <summary>
/// Escritura de la proyección de lugares de MDM (D-011, RV-SUITE-001 RS-13 de <c>unimar-scm</c>): crea o actualiza cada lugar con lo que publica
/// MDM (nombre, dirección, UBIGEO, coordenadas y vigencia), en una sola transacción, en <c>MdmLocations</c> por su id y en <c>Locations</c> por su
/// código. La segunda conserva el código ERP, que este topic no trae, y mantiene al día a la versión anterior de XMS, que solo lee esa tabla.
/// Repetir el mensaje deja las mismas filas.
/// </summary>
internal sealed class EfLocationProjectionStore(XmsDbContext db, TimeProvider time) : ILocationProjectionStore
{
    public async Task UpsertAsync(IReadOnlyList<ProjectedLocation> locations, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(locations);
        var codes = locations.Select(l => l.Code).Distinct(StringComparer.Ordinal).ToList();
        var existing = await db.Locations.Where(l => codes.Contains(l.PlaceCode)).ToDictionaryAsync(l => l.PlaceCode, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);
        var ids = locations.Where(l => l.ReferenceId is not null).Select(l => l.ReferenceId!.Value).Distinct().ToList();
        var known = await db.MdmLocations.Where(l => ids.Contains(l.MdmReferenceId)).ToDictionaryAsync(l => l.MdmReferenceId, cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        foreach (var location in locations)
        {
            if (location is { ReferenceId: { } id, OwnerId: { } owner })
            {
                if (!known.TryGetValue(id, out var place))
                {
                    place = new Persistence.Entities.MdmLocationEntry { MdmReferenceId = id };
                    db.MdmLocations.Add(place);
                    known[id] = place;
                }

                place.OwnerReferenceId = owner;
                place.PlaceCode = location.Code;
                Copy(location, place, now);
            }

            if (!existing.TryGetValue(location.Code, out var row))
            {
                row = new Persistence.Entities.LocationEntry { PlaceCode = location.Code };
                db.Locations.Add(row);
                existing[location.Code] = row;
            }

            Copy(location, row, now);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        db.ChangeTracker.Clear();
    }

    private static void Copy(ProjectedLocation location, Persistence.Entities.IProjectedPlace place, DateTimeOffset now)
    {
        place.Name = location.Name;
        place.Address = location.Address;
        place.Ubigeo = location.Ubigeo;
        place.Latitude = location.Latitude;
        place.Longitude = location.Longitude;
        place.Active = location.Active;
        place.UpdatedAt = now;
    }
}
