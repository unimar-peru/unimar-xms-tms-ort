using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Infrastructure.Persistence;

/// <summary>
/// Sin <c>ConnectionStrings:Xms</c> la app solo expone salud y ningún adaptador puede estar encendido (el arranque lo exige). Estos
/// puertos mantienen resoluble el grafo de servicios y fallan con el motivo si alguien los usa: no hay base que consultar.
/// </summary>
internal sealed class UnconfiguredCorrelationStore : ICorrelationStore
{
    private const string Reason = "La base de XMS no está configurada (ConnectionStrings:Xms): no hay correlación que consultar ni guardar.";

    public Task<OrderCorrelation?> FindAsync(AdapterCode adapter, OrderId orderId, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(Reason);

    public void Add(OrderCorrelation correlation) => throw new InvalidOperationException(Reason);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => throw new InvalidOperationException(Reason);
}

/// <inheritdoc cref="UnconfiguredCorrelationStore"/>
internal sealed class UnconfiguredStaleOrderReader : IStaleOrderReader
{
    public Task<StaleOrderPage> FindAsync(StaleOrderQuery query, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("La base de XMS no está configurada (ConnectionStrings:Xms): no hay órdenes que vigilar.");
}

/// <inheritdoc cref="UnconfiguredCorrelationStore"/>
internal sealed class UnconfiguredShortTransaction : IShortTransaction
{
    private const string Reason = "La base de XMS no está configurada (ConnectionStrings:Xms): no hay transacción que abrir.";

    public Task RunAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken) => throw new InvalidOperationException(Reason);

    public Task<bool> RunOnceAsync(OrderRequest request, Func<CancellationToken, Task> work, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(Reason);
}

/// <inheritdoc cref="UnconfiguredCorrelationStore"/>
internal sealed class UnconfiguredResultPublisher : IResultPublisher
{
    public void Stage(TmsOrderAcknowledgement acknowledgement, AcknowledgementTrace trace) =>
        throw new InvalidOperationException("El outbox de XMS no está configurado (ConnectionStrings:Xms): no hay dónde dejar el resultado.");
}

/// <inheritdoc cref="UnconfiguredCorrelationStore"/>
internal sealed class UnconfiguredEquivalenceCatalog : IEquivalenceCatalog
{
    public Task<EquivalenceSet> ResolveAsync(AdapterCode adapter, IReadOnlyCollection<EquivalenceRequest> requests, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("La base de XMS no está configurada (ConnectionStrings:Xms): no hay tablas de equivalencia que consultar.");
}

/// <inheritdoc cref="UnconfiguredCorrelationStore"/>
internal sealed class UnconfiguredLocationDirectory : ILocationDirectory
{
    public Task<IReadOnlyDictionary<LocationQuery, LocationMatch>> ResolveAsync(IReadOnlyCollection<LocationQuery> places, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("La base de XMS no está configurada (ConnectionStrings:Xms): no hay proyección de lugares que consultar.");
}

/// <summary>Sin base no hay proyección de lugares que escribir (sin base tampoco hay consumo de Kafka).</summary>
internal sealed class UnconfiguredLocationProjectionStore : ILocationProjectionStore
{
    public Task UpsertAsync(IReadOnlyList<ProjectedLocation> locations, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("La base de XMS no está configurada (ConnectionStrings:Xms): no hay proyección de lugares que escribir.");
}

/// <summary>Sin base no hay envíos que registrar ni consultar.</summary>
internal sealed class UnconfiguredDispatchStore : IDispatchStore
{
    private const string Reason = "La base de XMS no está configurada (ConnectionStrings:Xms): no hay envíos que consultar ni guardar.";

    public Task<DispatchRecord?> FindAsync(Guid dispatchId, CancellationToken cancellationToken) => throw new InvalidOperationException(Reason);

    public void Add(DispatchRecord dispatch) => throw new InvalidOperationException(Reason);
}

/// <summary>Sin base no hay anulaciones que guardar ni consultar.</summary>
internal sealed class UnconfiguredCancellationStore : ICancellationStore
{
    private const string Reason = "La base de XMS no está configurada (ConnectionStrings:Xms): no hay anulaciones que consultar ni guardar.";

    public Task<CancellationRecord?> FindAsync(string idempotencyKey, CancellationToken cancellationToken) => throw new InvalidOperationException(Reason);

    public void Add(CancellationRecord cancellation) => throw new InvalidOperationException(Reason);
}

/// <summary>Sin base no hay mapeos de cliente ni de transportista que consultar (D-061).</summary>
internal sealed class UnconfiguredPartyMappings : IPartyMappings
{
    public Task<PartyMapping?> ResolveAsync(PartyMappingQuery query, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("La base de XMS no está configurada (ConnectionStrings:Xms): no hay mapeos de cliente ni de transportista que consultar.");
}
