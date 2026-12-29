using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Homologation;

/// <summary>
/// Catálogos cuya equivalencia SIL → tercero es de XMS (D-011): tipo de carga, categoría, tipo de servicio, unidad y centro
/// de costo. Los datos de lugar NO están aquí: son de MDM (<see cref="ILocationDirectory"/>).
/// </summary>
public enum EquivalenceKind
{
    /// <summary>Tipo de carga.</summary>
    CargoType = 0,

    /// <summary>Categoría de carga.</summary>
    CargoCategory = 1,

    /// <summary>Tipo de servicio.</summary>
    ServiceType = 2,

    /// <summary>Unidad de cantidad.</summary>
    Unit = 3,

    /// <summary>Centro de costo.</summary>
    CostCenter = 4,
}

/// <summary>Una equivalencia: el código de SIL y el código y el nombre que el tercero espera.</summary>
/// <param name="SilCode">Código en SIL.</param>
/// <param name="TargetCode">Código en el tercero.</param>
/// <param name="TargetName">Nombre en el tercero.</param>
public sealed record Equivalence(string SilCode, string TargetCode, string TargetName);

/// <summary>Un código de SIL que se quiere traducir.</summary>
/// <param name="Kind">Catálogo.</param>
/// <param name="SilCode">Código en SIL.</param>
public sealed record EquivalenceRequest(EquivalenceKind Kind, string SilCode);

/// <summary>Las equivalencias encontradas para un lote de peticiones; lo que no figura, no tiene equivalencia.</summary>
public sealed class EquivalenceSet
{
    private readonly Dictionary<EquivalenceRequest, Equivalence> _found;

    /// <summary>Crea el conjunto con lo encontrado por petición.</summary>
    public EquivalenceSet(IReadOnlyDictionary<EquivalenceRequest, Equivalence> found)
    {
        ArgumentNullException.ThrowIfNull(found);
        _found = new Dictionary<EquivalenceRequest, Equivalence>(found);
    }

    /// <summary>La equivalencia de la petición, o <c>null</c> si no hay.</summary>
    public Equivalence? Find(EquivalenceKind kind, string silCode) =>
        _found.GetValueOrDefault(new EquivalenceRequest(kind, silCode));
}

/// <summary>
/// Puerto de las tablas de equivalencia de XMS (D-011), por adaptador. Se consulta por lote para no hacer una consulta por
/// código (N+1). El adaptador decide qué hacer con lo que no tiene equivalencia (RF-XMS-004).
/// </summary>
public interface IEquivalenceCatalog
{
    /// <summary>Resuelve el lote; solo devuelve las equivalencias vigentes.</summary>
    Task<EquivalenceSet> ResolveAsync(AdapterCode adapter, IReadOnlyCollection<EquivalenceRequest> requests, CancellationToken cancellationToken);
}
