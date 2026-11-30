using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Application.Adapters;

/// <summary>
/// Puerto del registro de adaptadores: la única fuente de códigos (regla 1 del catálogo). Ningún adaptador existe sin
/// fila, y de la fila sale el filtro por código exacto o por prefijo.
/// </summary>
public interface IAdapterRegistry
{
    /// <summary>Todos los adaptadores registrados.</summary>
    IReadOnlyList<AdapterRegistration> All { get; }

    /// <summary>Exige que <paramref name="code"/> esté registrado; si no, devuelve el error.</summary>
    Result<AdapterRegistration> Require(AdapterCode code);

    /// <summary>Los adaptadores que casan con el código exacto o con el prefijo de grupo.</summary>
    IReadOnlyList<AdapterRegistration> Find(AdapterSelector selector);
}
