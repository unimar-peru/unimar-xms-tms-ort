namespace Unimar.Xms.Application.Homologation;

/// <summary>
/// Datos de un lugar tal como MDM es dueño de ellos y XMS los proyecta (D-011): nombre y dirección exactos, UBIGEO y
/// coordenadas. Se envían siempre iguales (RF-XMS-004, CA-XMS-007).
/// </summary>
/// <param name="Code">Código del lugar en MDM.</param>
/// <param name="Name">Nombre exacto.</param>
/// <param name="Address">Dirección exacta.</param>
/// <param name="Ubigeo">UBIGEO.</param>
/// <param name="Latitude">Latitud como texto (0 si no existe).</param>
/// <param name="Longitude">Longitud como texto (0 si no existe).</param>
/// <param name="ErpCode">Código ERP del lugar, si existe.</param>
public sealed record LocationDetail(string Code, string Name, string Address, string Ubigeo, string Latitude, string Longitude, string? ErpCode);

/// <summary>Un lugar que nombra una orden.</summary>
/// <param name="Code">Código del lugar en MDM: solo es único dentro de su empresa.</param>
/// <param name="ReferenceId">Id del lugar en MDM (<c>mdmReferenceId</c>), único en toda la suite; <c>null</c> si quien envía la orden no lo trae.</param>
public sealed record LocationQuery(string Code, Guid? ReferenceId = null);

/// <summary>Qué salió de buscar un lugar.</summary>
public enum LocationOutcome
{
    /// <summary>No está proyectado o no está vigente.</summary>
    Missing = 0,

    /// <summary>Encontrado y vigente.</summary>
    Found = 1,

    /// <summary>Su id no está proyectado y el código es de otro lugar de MDM: usarlo daría la dirección de otra empresa.</summary>
    CodeOfAnotherPlace = 2,

    /// <summary>Sin id, y varias empresas usan el código: no hay con qué elegir.</summary>
    Ambiguous = 3,
}

/// <summary>El resultado de buscar un lugar.</summary>
/// <param name="Outcome">Qué salió.</param>
/// <param name="Detail">Los datos del lugar; solo si se encontró.</param>
public sealed record LocationMatch(LocationOutcome Outcome, LocationDetail? Detail = null);

/// <summary>Puerto de la proyección de lugares de MDM que mantiene XMS (D-011); XMS no es dueño de estos datos.</summary>
public interface ILocationDirectory
{
    /// <summary>Busca los lugares con la regla de <see cref="LocationMatcher"/>; hay una respuesta por cada lugar pedido.</summary>
    Task<IReadOnlyDictionary<LocationQuery, LocationMatch>> ResolveAsync(IReadOnlyCollection<LocationQuery> places, CancellationToken cancellationToken);
}

/// <summary>Un lugar proyectado con su id de MDM.</summary>
/// <param name="ReferenceId">Id del lugar en MDM.</param>
/// <param name="OwnerId">Id en MDM de la empresa dueña del lugar.</param>
/// <param name="Active">Si está vigente.</param>
/// <param name="Detail">Sus datos.</param>
public sealed record ReferencedLocation(Guid ReferenceId, Guid OwnerId, bool Active, LocationDetail Detail);

/// <summary>El lugar guardado solo por su código: sembrado a mano, o el último que llegó de MDM con ese código.</summary>
/// <param name="Active">Si está vigente.</param>
/// <param name="Detail">Sus datos.</param>
public sealed record CodedLocation(bool Active, LocationDetail Detail);

/// <summary>La regla con la que se busca un lugar: por su id de MDM y, si no se puede, por su código sin adivinar la empresa. Función pura.</summary>
public static class LocationMatcher
{
    /// <summary>Busca <paramref name="place"/>.</summary>
    /// <param name="place">El lugar que nombra la orden.</param>
    /// <param name="referenced">Los lugares con id de MDM que comparten su id o su código, vigentes o no.</param>
    /// <param name="coded">El lugar guardado por ese código, si hay.</param>
    public static LocationMatch Match(LocationQuery place, IReadOnlyCollection<ReferencedLocation> referenced, CodedLocation? coded)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(referenced);
        var sameCode = referenced.Where(l => string.Equals(l.Detail.Code, place.Code, StringComparison.Ordinal)).ToList();
        var severalOwners = sameCode.Select(l => l.OwnerId).Distinct().Skip(1).Any();
        if (place.ReferenceId is not { } id)
        {
            return severalOwners ? new LocationMatch(LocationOutcome.Ambiguous) : ByCode(coded);
        }

        if (referenced.FirstOrDefault(l => l.ReferenceId == id) is { } found)
        {
            // El código ERP se carga por código: solo es de este lugar si ninguna otra empresa lo usa.
            var erpCode = severalOwners ? null : coded?.Detail.ErpCode;

            // Un lugar dado de baja no se reemplaza por otro con su código.
            return found.Active
                ? new LocationMatch(LocationOutcome.Found, found.Detail with { ErpCode = erpCode })
                : new LocationMatch(LocationOutcome.Missing);
        }

        return sameCode.Count > 0 ? new LocationMatch(LocationOutcome.CodeOfAnotherPlace) : ByCode(coded);
    }

    private static LocationMatch ByCode(CodedLocation? coded) =>
        coded is { Active: true } ? new LocationMatch(LocationOutcome.Found, coded.Detail) : new LocationMatch(LocationOutcome.Missing);
}
