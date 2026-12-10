namespace Unimar.Xms.Infrastructure.Persistence;

/// <summary>Esquemas de XMS en su base (esquema por contexto, UMS-087): sin claves foráneas hacia otros contextos.</summary>
public static class XmsSchemas
{
    /// <summary>Tabla de correlación (RF-XMS-014).</summary>
    public const string Correlation = "xms_correlation";

    /// <summary>Tablas de equivalencia SIL → tercero y proyección de lugares de MDM (D-011).</summary>
    public const string Homologation = "xms_homologation";

    /// <summary>
    /// Tablas propias del adaptador <c>LGW-ORT-06</c> (D-061): los mapeos de cliente y transportista de SIL al TMS, una tabla por mapeo y por
    /// sistema externo de origen y de destino.
    /// </summary>
    public const string Ort06Adapter = "xms_lgw_ort06";

    /// <summary>Inbox y outbox del bloque de mensajería, y la historia de migraciones.</summary>
    public const string Messaging = "xms_messaging";
}
