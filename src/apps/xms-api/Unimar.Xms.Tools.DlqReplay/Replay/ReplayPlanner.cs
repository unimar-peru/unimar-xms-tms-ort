using System.Text.Json;

namespace Unimar.Xms.Tools.DlqReplay.Replay;

/// <summary>Por qué un mensaje de la cola de errores no se repite.</summary>
public enum SkipReason
{
    /// <summary>No cumple el filtro pedido (orden, <c>erpCodigo</c>, posición u hora).</summary>
    OutsideFilter,

    /// <summary>No tiene clave: sin ella no se conserva el orden por orden.</summary>
    NoKey,

    /// <summary>No tiene cuerpo.</summary>
    NoBody,

    /// <summary>El cuerpo no es JSON legible (mensaje envenenado): volvería a la cola de errores.</summary>
    UnreadableBody,

    /// <summary>El cuerpo no trae una orden válida (<c>orderId</c> y <c>version</c> positiva).</summary>
    InvalidOrder,

    /// <summary>El <c>orderId</c> del cuerpo no coincide con la clave: repetirlo rompería el orden por orden.</summary>
    KeyMismatch,

    /// <summary>La cola de errores no dice de qué topic vino (falta <c>unimar.dlq.source-topic</c>).</summary>
    NoSourceTopic,

    /// <summary>El topic de origen no es el de evento del expediente de SIL: no es una orden de este flujo.</summary>
    UnexpectedSourceTopic,
}

/// <summary>Nombres de los motivos tal como se escriben en el resumen y en el registro.</summary>
public static class SkipReasons
{
    /// <summary>El nombre estable del motivo (español, sin espacios).</summary>
    public static string Wire(this SkipReason reason) => reason switch
    {
        SkipReason.OutsideFilter => "fuera-de-filtro",
        SkipReason.NoKey => "sin-clave",
        SkipReason.NoBody => "sin-cuerpo",
        SkipReason.UnreadableBody => "cuerpo-ilegible",
        SkipReason.InvalidOrder => "orden-invalida",
        SkipReason.KeyMismatch => "clave-incoherente",
        SkipReason.NoSourceTopic => "sin-topic-origen",
        SkipReason.UnexpectedSourceTopic => "topic-origen-inesperado",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "Motivo de omisión desconocido."),
    };
}

/// <summary>La decisión sobre un mensaje: repetirlo hacia <see cref="Destination"/>, u omitirlo por <see cref="Reason"/>.</summary>
public sealed record ReplayDecision(SkipReason? Reason, string? Destination, string? OrderId, string? ErpCode)
{
    /// <summary>Si el mensaje se repite.</summary>
    public bool Replay => Reason is null;

    /// <summary>Omitir por un motivo.</summary>
    public static ReplayDecision Skip(SkipReason reason) => new(reason, null, null, null);
}

/// <summary>
/// Reglas de qué mensaje de la cola de errores se repite. Lógica pura: el filtro lo pide la persona operadora y la herramienta no
/// decide por su cuenta; lo que SÍ comprueba es que el mensaje se pueda repetir con garantías (clave, cuerpo y origen coherentes).
/// </summary>
public static class ReplayPlanner
{
    /// <summary>Cabecera que la cola de errores del bloque de mensajería pone con el topic del que vino el mensaje.</summary>
    public const string SourceTopicHeader = "unimar.dlq.source-topic";

    /// <summary>Decide qué hacer con un mensaje.</summary>
    public static ReplayDecision Decide(DeadLetter letter, ReplayFilter filter)
    {
        ArgumentNullException.ThrowIfNull(letter);
        ArgumentNullException.ThrowIfNull(filter);
        if (!InMetadataRange(letter, filter))
        {
            return ReplayDecision.Skip(SkipReason.OutsideFilter);
        }

        if (letter.Key is not { Length: > 0 })
        {
            return ReplayDecision.Skip(SkipReason.NoKey);
        }

        return DecideByBody(letter, filter);
    }

    private static ReplayDecision DecideByBody(DeadLetter letter, ReplayFilter filter)
    {
        var body = ReadBody(letter.Value);
        if (body.Skip is { } reason)
        {
            return ReplayDecision.Skip(reason);
        }

        var order = body.Order!;
        if (!string.Equals(order.JobId, letter.KeyText, StringComparison.Ordinal))
        {
            return ReplayDecision.Skip(SkipReason.KeyMismatch);
        }

        if (filter.Orders.Count > 0 && !filter.Orders.Contains(order.OrderId!))
        {
            return ReplayDecision.Skip(SkipReason.OutsideFilter);
        }

        if (filter.ErpCodes.Count > 0 && (order.ErpCode is null || !filter.ErpCodes.Contains(order.ErpCode)))
        {
            return ReplayDecision.Skip(SkipReason.OutsideFilter);
        }

        return DecideBySource(letter, order);
    }

    /// <summary>Topic de origen de las órdenes que se repiten: el de evento del expediente de SIL (D-055).</summary>
    public const string OriginTopic = Application.Orders.ServiceOrderSentContract.Topic;

    private static ReplayDecision DecideBySource(DeadLetter letter, OrderBody order)
    {
        var source = letter.HeaderText(SourceTopicHeader);
        if (string.IsNullOrWhiteSpace(source))
        {
            return ReplayDecision.Skip(SkipReason.NoSourceTopic);
        }

        return string.Equals(source, OriginTopic, StringComparison.Ordinal)
            ? new ReplayDecision(null, source, order.OrderId, order.ErpCode)
            : ReplayDecision.Skip(SkipReason.UnexpectedSourceTopic);
    }

    private static bool InMetadataRange(DeadLetter letter, ReplayFilter filter) =>
        (filter.FromOffset is null || letter.Offset >= filter.FromOffset)
        && (filter.ToOffset is null || letter.Offset <= filter.ToOffset)
        && (filter.From is null || letter.Timestamp >= filter.From)
        && (filter.To is null || letter.Timestamp <= filter.To);

    private static BodyReading ReadBody(byte[]? value)
    {
        if (value is not { Length: > 0 })
        {
            return new BodyReading(SkipReason.NoBody, null);
        }

        var order = OrderBody.TryRead(value);
        return order switch
        {
            null => new BodyReading(SkipReason.UnreadableBody, null),
            { IsValid: false } => new BodyReading(SkipReason.InvalidOrder, null),
            _ => new BodyReading(null, order),
        };
    }

    private sealed record BodyReading(SkipReason? Skip, OrderBody? Order);
}

/// <summary>
/// Lo que la herramienta lee del <c>ServiceOrderSent</c> de SIL (D-055): el expediente (<c>job.id</c>, la clave del registro), la orden
/// (<c>sentOrder.id</c>), la versión de su solicitud (<c>sentRequest.version</c>) y el «Número ERP» (<c>sentOrder.code</c>); nada más se
/// interpreta.
/// </summary>
internal sealed record OrderBody(string? JobId, string? OrderId, long Version, string? ErpCode)
{
    /// <summary>Hay expediente, orden y versión positiva.</summary>
    public bool IsValid => !string.IsNullOrWhiteSpace(JobId) && !string.IsNullOrWhiteSpace(OrderId) && Version > 0;

    /// <summary>Lee el cuerpo; <c>null</c> si no es un objeto JSON.</summary>
    public static OrderBody? TryRead(byte[] value)
    {
        try
        {
            using var document = JsonDocument.Parse(value);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                ? new OrderBody(Text(root, "job", "id"), Text(root, "sentOrder", "id"), Number(root, "sentRequest", "version"), Text(root, "sentOrder", "code"))
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement? Child(JsonElement root, string node, string name) =>
        root.TryGetProperty(node, out var parent) && parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) ? value : null;

    private static string? Text(JsonElement root, string node, string name) =>
        Child(root, node, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static long Number(JsonElement root, string node, string name) =>
        Child(root, node, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out var number) ? number : 0;
}
