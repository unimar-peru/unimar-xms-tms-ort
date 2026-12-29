namespace Unimar.Xms.Infrastructure.Persistence.Entities;

/// <summary>
/// Fila de la tabla de equivalencias <c>[xms_homologation].[Equivalences]</c> (D-011): un código de SIL, el código y el nombre que
/// el tercero espera, por adaptador y catálogo. Sin clave foránea hacia otro contexto (UMS-087). Los nombres de columna son
/// propuesta local.
/// </summary>
public sealed class EquivalenceEntry
{
    /// <summary>Identidad de la fila.</summary>
    public Guid Id { get; set; }

    /// <summary>Código del adaptador (<c>LGW-ORT-06</c>).</summary>
    public string AdapterCode { get; set; } = string.Empty;

    /// <summary>Catálogo (<c>CargoType</c>, <c>CargoCategory</c>, <c>ServiceType</c>, <c>Unit</c>, <c>CostCenter</c>).</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>Código en SIL.</summary>
    public string SilCode { get; set; } = string.Empty;

    /// <summary>Código en el tercero.</summary>
    public string TargetCode { get; set; } = string.Empty;

    /// <summary>Nombre en el tercero.</summary>
    public string TargetName { get; set; } = string.Empty;

    /// <summary>Si está vigente; una equivalencia dada de baja no se usa y su historia se conserva.</summary>
    public bool Active { get; set; } = true;

    /// <summary>Última modificación.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Lo que MDM publica de un lugar, igual en las dos tablas de lugares.</summary>
internal interface IProjectedPlace
{
    string Name { get; set; }

    string Address { get; set; }

    string Ubigeo { get; set; }

    string Latitude { get; set; }

    string Longitude { get; set; }

    bool Active { get; set; }

    DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// Fila de <c>[xms_homologation].[MdmLocations]</c>: un lugar de MDM por su id, único en toda la suite (D-011). El código solo es único dentro
/// de su empresa, así que se puede repetir entre filas. XMS no es dueño de estos datos y no los edita.
/// </summary>
public sealed class MdmLocationEntry : IProjectedPlace
{
    /// <summary>Id del lugar en MDM (clave): de la empresa, del establecimiento o del lugar de llenado.</summary>
    public Guid MdmReferenceId { get; set; }

    /// <summary>Id en MDM de la empresa dueña del lugar.</summary>
    public Guid OwnerReferenceId { get; set; }

    /// <summary>Código del lugar en MDM.</summary>
    public string PlaceCode { get; set; } = string.Empty;

    /// <summary>Nombre exacto.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Dirección exacta.</summary>
    public string Address { get; set; } = string.Empty;

    /// <summary>UBIGEO.</summary>
    public string Ubigeo { get; set; } = string.Empty;

    /// <summary>Latitud como texto (0 si no existe).</summary>
    public string Latitude { get; set; } = "0";

    /// <summary>Longitud como texto (0 si no existe).</summary>
    public string Longitude { get; set; } = "0";

    /// <summary>Si está vigente.</summary>
    public bool Active { get; set; } = true;

    /// <summary>Última modificación proyectada.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// Fila de <c>[xms_homologation].[Locations]</c>: un lugar por su código (D-011). Guarda los sembrados a mano, que no tienen id de MDM, el
/// código ERP y, por cada código, el último lugar que llegó de MDM. No distingue empresas: para eso está <see cref="MdmLocationEntry"/>.
/// </summary>
public sealed class LocationEntry : IProjectedPlace
{
    /// <summary>Código del lugar en MDM (clave).</summary>
    public string PlaceCode { get; set; } = string.Empty;

    /// <summary>Nombre exacto.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Dirección exacta.</summary>
    public string Address { get; set; } = string.Empty;

    /// <summary>UBIGEO.</summary>
    public string Ubigeo { get; set; } = string.Empty;

    /// <summary>Latitud como texto (0 si no existe).</summary>
    public string Latitude { get; set; } = "0";

    /// <summary>Longitud como texto (0 si no existe).</summary>
    public string Longitude { get; set; } = "0";

    /// <summary>Código ERP del lugar, si existe.</summary>
    public string? ErpCode { get; set; }

    /// <summary>Si está vigente.</summary>
    public bool Active { get; set; } = true;

    /// <summary>Última modificación proyectada.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}
