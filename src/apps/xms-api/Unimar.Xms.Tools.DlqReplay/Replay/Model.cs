using System.Text;

namespace Unimar.Xms.Tools.DlqReplay.Replay;

/// <summary>Una cabecera de Kafka tal como viaja: nombre y bytes (no se asume texto).</summary>
public sealed record MessageHeader(string Name, byte[] Value);

/// <summary>Un mensaje leído de la cola de errores, con su posición, para decidir si se repite.</summary>
/// <param name="Topic">Topic de la cola de errores (<c>dlq.xms-lgw-ort-06</c>).</param>
/// <param name="Partition">Partición del mensaje en la cola de errores.</param>
/// <param name="Offset">Posición del mensaje en la cola de errores.</param>
/// <param name="Timestamp">Marca de tiempo del registro en la cola de errores.</param>
/// <param name="Key">Clave tal cual (id de la orden); <c>null</c> si no tiene.</param>
/// <param name="Value">Cuerpo tal cual; <c>null</c> si no tiene.</param>
/// <param name="Headers">Todas las cabeceras, en su orden.</param>
public sealed record DeadLetter(
    string Topic,
    int Partition,
    long Offset,
    DateTimeOffset Timestamp,
    byte[]? Key,
    byte[]? Value,
    IReadOnlyList<MessageHeader> Headers)
{
    /// <summary>La última cabecera con ese nombre, leída como texto UTF-8; <c>null</c> si no existe.</summary>
    public string? HeaderText(string name)
    {
        var header = Headers.LastOrDefault(h => string.Equals(h.Name, name, StringComparison.Ordinal));
        return header is null ? null : Encoding.UTF8.GetString(header.Value);
    }

    /// <summary>La clave como texto UTF-8; <c>null</c> si no tiene.</summary>
    public string? KeyText => Key is null ? null : Encoding.UTF8.GetString(Key);
}

/// <summary>Lo que se publica de nuevo: la misma clave y el mismo cuerpo, con las cabeceras de la repetición.</summary>
public sealed record ReplayMessage(byte[] Key, byte[]? Value, IReadOnlyList<MessageHeader> Headers);

/// <summary>Dónde quedó lo publicado.</summary>
public sealed record DeliveryRecord(string Topic, int Partition, long Offset);

/// <summary>Rango de posiciones de la cola de errores que se lee (cada partición por separado); sin límite si es <c>null</c>.</summary>
public sealed record OffsetRange(long? From, long? To);

/// <summary>Qué mensajes de la cola de errores son candidatos. Sin ningún criterio, <see cref="HasCriteria"/> es falso.</summary>
public sealed record ReplayFilter
{
    /// <summary>Ids de orden (clave del mensaje) que se aceptan; vacío = todos.</summary>
    public IReadOnlySet<string> Orders { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary><c>erpCodigo</c> del cuerpo que se aceptan; vacío = todos.</summary>
    public IReadOnlySet<string> ErpCodes { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Primera posición de la cola de errores que se lee (incluida).</summary>
    public long? FromOffset { get; init; }

    /// <summary>Última posición de la cola de errores que se lee (incluida).</summary>
    public long? ToOffset { get; init; }

    /// <summary>Desde esta hora (incluida) según la marca de tiempo del registro en la cola de errores.</summary>
    public DateTimeOffset? From { get; init; }

    /// <summary>Hasta esta hora (incluida) según la marca de tiempo del registro en la cola de errores.</summary>
    public DateTimeOffset? To { get; init; }

    /// <summary>Si al menos un criterio acota qué se repite.</summary>
    public bool HasCriteria => Orders.Count > 0 || ErpCodes.Count > 0 || FromOffset is not null || ToOffset is not null || From is not null || To is not null;

    /// <summary>El rango de posiciones que debe leer la fuente.</summary>
    public OffsetRange Range => new(FromOffset, ToOffset);
}

/// <summary>Lo que la persona operadora pidió: qué adaptador, si ejecuta de verdad, el tope y el filtro.</summary>
/// <param name="Adapter">Adaptador cuya cola de errores se lee (uno por ejecución).</param>
/// <param name="Execute"><c>false</c> (por omisión) = simulacro: no publica nada.</param>
/// <param name="Limit">Tope de mensajes que se repiten por ejecución.</param>
/// <param name="Filter">Qué mensajes son candidatos.</param>
public sealed record ReplayOptions(Domain.Adapters.AdapterCode Adapter, bool Execute, int Limit, ReplayFilter Filter)
{
    /// <summary>Tope por omisión: bajo a propósito, para que repetir muchas órdenes sea una decisión explícita.</summary>
    public const int DefaultLimit = 10;

    /// <summary>Techo del tope: una ejecución no repite más que esto aunque se pida.</summary>
    public const int MaxLimit = 1000;
}

/// <summary>Identificador y reloj de una ejecución: de ahí salen el <c>runId</c> y la hora de la marca <c>xms-replay</c>.</summary>
public sealed record ReplayRun(string Id, TimeProvider Clock);
