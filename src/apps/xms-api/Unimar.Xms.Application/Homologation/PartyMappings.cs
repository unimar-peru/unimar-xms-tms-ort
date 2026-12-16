using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Homologation;

/// <summary>Tipo de tercero de la orden cuyo mapeo es de XMS (D-061): cliente o transportista.</summary>
public enum PartyKind
{
    /// <summary>Cliente de la orden (F-002).</summary>
    Customer = 0,

    /// <summary>Transportista terrestre de la orden (F-003); no es la naviera.</summary>
    Carrier = 1,
}

/// <summary>Nombres de los sistemas externos de origen y de destino de los mapeos de terceros: uno solo para quien consulta y quien registra la tabla.</summary>
public static class PartySystems
{
    /// <summary>SIL, sistema de origen del código y del identificador tributario del tercero.</summary>
    public const string Sil = "SIL";

    /// <summary>LOGAWARE, sistema de destino (TMS).</summary>
    public const string Logaware = "LOGAWARE";
}

/// <summary>
/// Ruta de un mapeo de terceros: el adaptador que lo usa y los sistemas externos de origen y de destino. Cada ruta tiene su propia tabla
/// por tipo de tercero (un mapeo, una tabla, por adaptador y por sistema externo, D-061); la tabla genérica de equivalencias no se usa
/// para esto.
/// </summary>
/// <param name="Adapter">Adaptador que usa el mapeo (<c>LGW-ORT-06</c>).</param>
/// <param name="SourceSystem">Sistema de origen del tercero (<c>SIL</c>).</param>
/// <param name="TargetSystem">Sistema de destino del documento (<c>LOGAWARE</c>).</param>
public sealed record PartyMappingRoute(AdapterCode Adapter, string SourceSystem, string TargetSystem)
{
    /// <inheritdoc />
    public override string ToString() => $"{Adapter}:{SourceSystem}->{TargetSystem}";
}

/// <summary>Por qué dato del sistema de origen se busca el tercero.</summary>
public enum PartyKeyType
{
    /// <summary>Código interno del tercero en SIL (columna <c>SilCode</c>).</summary>
    SilCode = 0,

    /// <summary>Identificador tributario con que SIL envía al tercero (columna <c>SilTaxId</c>): el respaldo cuando no hay código.</summary>
    TaxId = 1,
}

/// <summary>
/// La llave con que se busca un tercero (D-061): su código SIL si el evento lo trae; si no, su identificador tributario. Nunca las dos a
/// la vez: con código, el identificador tributario no se mira.
/// </summary>
/// <param name="Type">Código o identificador tributario.</param>
/// <param name="Value">El valor tal como lo envía SIL (se compara exacto).</param>
public sealed record PartyKey(PartyKeyType Type, string Value)
{
    /// <summary>La llave de un tercero: el código si lo hay; si no, el identificador tributario; <c>null</c> si no hay ninguno de los dos.</summary>
    public static PartyKey? Of(string? silCode, string? taxId)
    {
        if (!string.IsNullOrWhiteSpace(silCode))
        {
            return new PartyKey(PartyKeyType.SilCode, silCode);
        }

        return string.IsNullOrWhiteSpace(taxId) ? null : new PartyKey(PartyKeyType.TaxId, taxId);
    }
}

/// <summary>Un mapeo de tercero: cómo lo identifica el sistema de origen y su documento y razón social en el destino.</summary>
/// <param name="SilCode">Código interno del tercero en el origen, si la fila lo tiene.</param>
/// <param name="SilTaxId">Identificador tributario con que el origen envía al tercero, si la fila lo tiene.</param>
/// <param name="TargetDocument">Documento de identidad tal como está registrado en el destino.</param>
/// <param name="TargetName">Razón social en el destino.</param>
public sealed record PartyMapping(string? SilCode, string? SilTaxId, string TargetDocument, string TargetName);

/// <summary>
/// Una consulta de mapeo: la ruta, el tipo de tercero y la llave. Agrupa los parámetros para que el puerto no crezca con cada criterio
/// (Sonar S107).
/// </summary>
/// <param name="Route">Ruta del mapeo (adaptador, sistema de origen, sistema de destino).</param>
/// <param name="Kind">Cliente o transportista.</param>
/// <param name="Key">Código SIL o identificador tributario.</param>
public sealed record PartyMappingQuery(PartyMappingRoute Route, PartyKind Kind, PartyKey Key);

/// <summary>
/// Puerto de los mapeos de cliente y transportista de XMS (D-061). Resuelve por código SIL o por identificador tributario y solo
/// devuelve un mapeo vigente; sin él, la orden no se envía (RF-XMS-004) y nunca viaja el dato de SIL sin mapear. Una ruta sin tabla es
/// un defecto de configuración y se lanza como <see cref="InvalidOperationException"/>, no como rechazo de la orden.
/// </summary>
public interface IPartyMappings
{
    /// <summary>El mapeo vigente de la llave pedida (comparación exacta), o <c>null</c> si no hay.</summary>
    Task<PartyMapping?> ResolveAsync(PartyMappingQuery query, CancellationToken cancellationToken);
}
