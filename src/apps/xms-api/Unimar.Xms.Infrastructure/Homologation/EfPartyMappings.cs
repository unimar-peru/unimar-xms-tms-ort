using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Infrastructure.Persistence;
using Unimar.Xms.Infrastructure.Persistence.Entities;

namespace Unimar.Xms.Infrastructure.Homologation;

/// <summary>
/// Los mapeos de cliente y transportista sobre SQL Server (D-061). Cada ruta (adaptador, sistema de origen, sistema de destino) y tipo de
/// tercero tiene su propia tabla, que elige <see cref="PartyMappingTables"/>. Es de solo lectura y abre su propio ámbito por consulta, como
/// <see cref="EfEquivalenceCatalog"/>: los módulos de adaptador son singleton, el contexto es por ámbito y la lectura no debe compartir la
/// transacción del inbox. Una consulta por tercero, sin seguimiento de cambios, solo de lo vigente y por el índice único de la llave.
/// </summary>
internal sealed class EfPartyMappings(IServiceScopeFactory scopes, PartyMappingTables tables) : IPartyMappings
{
    public async Task<PartyMapping?> ResolveAsync(PartyMappingQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(query.Key);
        var table = tables.For(query.Route, query.Kind);
        if (string.IsNullOrEmpty(query.Key.Value))
        {
            return null;
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<XmsDbContext>();
        var mapping = await table(db, query.Key, cancellationToken).ConfigureAwait(false);

        // SQL Server iguala un varchar con espacios al final aun en BIN2 (relleno ANSI): la comparación exacta se confirma aquí, como en
        // EfEquivalenceCatalog.
        var stored = query.Key.Type == PartyKeyType.SilCode ? mapping?.SilCode : mapping?.SilTaxId;
        return string.Equals(stored, query.Key.Value, StringComparison.Ordinal) ? mapping : null;
    }
}

/// <summary>
/// El registro de qué tabla atiende cada ruta y tipo de tercero: un mapeo, una tabla, por adaptador y por sistema externo de origen y de
/// destino (D-061). Una ruta sin tabla es un defecto de configuración, no un rechazo de la orden.
/// </summary>
internal sealed class PartyMappingTables
{
    private readonly Dictionary<(PartyMappingRoute Route, PartyKind Kind), PartyQuery> _tables = [];

    /// <summary>La consulta de una tabla de mapeo: el mapeo vigente de la llave pedida.</summary>
    internal delegate Task<PartyMapping?> PartyQuery(XmsDbContext db, PartyKey key, CancellationToken cancellationToken);

    /// <summary>Las tablas de XMS: cliente y transportista de <c>LGW-ORT-06</c>, de SIL a LOGAWARE.</summary>
    public static PartyMappingTables Default { get; } = new PartyMappingTables()
        .Register(new PartyMappingRoute(AdapterCatalog.LogawareOrt06, PartySystems.Sil, PartySystems.Logaware), PartyKind.Customer, db => db.Ort06CustomerMappings)
        .Register(new PartyMappingRoute(AdapterCatalog.LogawareOrt06, PartySystems.Sil, PartySystems.Logaware), PartyKind.Carrier, db => db.Ort06CarrierMappings);

    /// <summary>Las rutas y tipos registrados.</summary>
    public IReadOnlyCollection<(PartyMappingRoute Route, PartyKind Kind)> Registered => _tables.Keys;

    /// <summary>Asocia la ruta y el tipo de tercero a su tabla.</summary>
    public PartyMappingTables Register<TEntry>(PartyMappingRoute route, PartyKind kind, Func<XmsDbContext, DbSet<TEntry>> table)
        where TEntry : class, IPartyMappingEntry
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentNullException.ThrowIfNull(table);
        _tables.Add((route, kind), (db, key, cancellationToken) =>
        {
            var value = key.Value;
            var rows = table(db).AsNoTracking().Where(e => e.Active);
            rows = key.Type == PartyKeyType.SilCode ? rows.Where(e => e.SilCode == value) : rows.Where(e => e.SilTaxId == value);
            return rows.Select(e => new PartyMapping(e.SilCode, e.SilTaxId, e.TargetDocument, e.TargetName)).FirstOrDefaultAsync(cancellationToken);
        });
        return this;
    }

    /// <summary>La consulta de la tabla de la ruta; lanza <see cref="InvalidOperationException"/> si la ruta no tiene tabla.</summary>
    public PartyQuery For(PartyMappingRoute route, PartyKind kind) =>
        _tables.TryGetValue((route, kind), out var query)
            ? query
            : throw new InvalidOperationException($"No hay tabla de mapeo de {kind} para la ruta {route}: cada mapeo necesita su propia tabla en XMS (D-061).");
}
