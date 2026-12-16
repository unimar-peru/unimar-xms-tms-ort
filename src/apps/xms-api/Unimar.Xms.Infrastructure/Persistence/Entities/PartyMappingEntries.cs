namespace Unimar.Xms.Infrastructure.Persistence.Entities;

/// <summary>
/// Columnas comunes de una tabla de mapeo de terceros (cliente o transportista): un mapeo, una tabla, por adaptador y por sistema externo
/// de origen y de destino (D-061). La fila se encuentra por el código SIL o, de respaldo, por el identificador tributario con que SIL envía
/// al tercero; cada uno es único entre las filas que lo tienen y al menos uno está presente. Sin clave foránea hacia otro contexto
/// (UMS-087). Los tipos se nombran por el adaptador (<c>Ort06…</c>) y no por el tercero: el núcleo no contiene tipos con el nombre de
/// LOGAWARE (prueba de capas); el nombre del tercero vive solo en la tabla.
/// </summary>
public interface IPartyMappingEntry
{
    /// <summary>Código interno del tercero en el sistema de origen, si la fila lo tiene (se compara exacto).</summary>
    string? SilCode { get; }

    /// <summary>Identificador tributario con que el sistema de origen envía al tercero, si la fila lo tiene (se compara exacto).</summary>
    string? SilTaxId { get; }

    /// <summary>Documento de identidad tal como está registrado en el destino (el que viaja en <c>*DctoIdentidadNumero</c>).</summary>
    string TargetDocument { get; }

    /// <summary>Razón social en el destino.</summary>
    string TargetName { get; }

    /// <summary>Si está vigente; un mapeo dado de baja no se usa y su historia se conserva.</summary>
    bool Active { get; }
}

/// <summary>
/// Fila de <c>[xms_lgw_ort06].[Sil_Logaware_Clientes]</c>: el cliente de SIL (su código o, de respaldo, su RUC) y el cliente de LOGAWARE
/// al que corresponde (F-002, D-061). El mapeo es de XMS, no de MDM. Los nombres de columna son propuesta local.
/// </summary>
public sealed class Ort06CustomerMappingEntry : IPartyMappingEntry
{
    /// <summary>Identidad de la fila (técnica; la llave de negocio es el código o el RUC de SIL).</summary>
    public int Id { get; set; }

    /// <inheritdoc />
    public string? SilCode { get; set; }

    /// <inheritdoc />
    public string? SilTaxId { get; set; }

    /// <inheritdoc />
    public string TargetDocument { get; set; } = string.Empty;

    /// <summary>Código ERP (<c>codigoERP</c>) del cliente en LOGAWARE; con el RUC es la clave de homologación del maestro.</summary>
    public string? TargetErpCode { get; set; }

    /// <inheritdoc />
    public string TargetName { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Active { get; set; } = true;

    /// <summary>Última modificación.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// Fila de <c>[xms_lgw_ort06].[Sil_Logaware_Transportistas]</c>: el transportista terrestre de SIL (su código o, de respaldo, su RUC) y el
/// proveedor de LOGAWARE al que corresponde (F-003, D-061). El mapeo es de XMS, no de MDM. Los nombres de columna son propuesta local.
/// </summary>
public sealed class Ort06CarrierMappingEntry : IPartyMappingEntry
{
    /// <summary>Identidad de la fila (técnica; la llave de negocio es el código o el RUC de SIL).</summary>
    public int Id { get; set; }

    /// <inheritdoc />
    public string? SilCode { get; set; }

    /// <inheritdoc />
    public string? SilTaxId { get; set; }

    /// <inheritdoc />
    public string TargetDocument { get; set; } = string.Empty;

    /// <summary>Código ERP (<c>codigoERP</c>) del proveedor en LOGAWARE.</summary>
    public string? TargetErpCode { get; set; }

    /// <inheritdoc />
    public string TargetName { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Active { get; set; } = true;

    /// <summary>Última modificación.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}
