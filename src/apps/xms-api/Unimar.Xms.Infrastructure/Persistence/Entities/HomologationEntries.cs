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

/// <summary>
/// Fila de la proyección de lugares <c>[xms_homologation].[Locations]</c>: los datos exactos de un lugar tal como MDM es dueño
/// de ellos y XMS los proyecta (D-011). XMS no es dueño de estos datos y no los edita.
/// </summary>
public sealed class LocationEntry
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
