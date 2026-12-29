using System.Text.Json;
using System.Text.Json.Serialization;
using Unimar.Shells.Net.Messaging;

namespace Unimar.Xms.Application.Orders;

/// <summary>
/// Contrato de entrada (D-055): EV-06 «orden de servicio enviada» de SIL, dueño del evento (ADR-0097 D6), en su topic de evento del
/// expediente. AsyncAPI <c>asyncapi-expediente-sil-001.yaml</c> 0.8.0 de <c>unimar-scm</c>. Clave del registro = id del expediente;
/// <c>ce_id</c> = id del envío. XMS filtra por <c>ce_type</c> exacto e ignora y confirma el resto del topic (ADR-0249 D6).
/// </summary>
public static class ServiceOrderSentContract
{
    /// <summary>Topic de evento del expediente de SIL.</summary>
    public const string Topic = "sil.job.event";

    /// <summary><c>ce_type</c> de la orden de servicio enviada al TMS.</summary>
    public const string EventType = "sil.job.service-order-sent";

    /// <summary>Única versión del cuerpo que XMS lee; otra versión llega en otro topic (ADR-0249 D6).</summary>
    public const int SupportedSchemaVersion = 1;

    /// <summary>
    /// Base de la versión comparable: <c>sentRequest.version × DispatchSequenceSpan + dispatch.sequence</c> (D-055). El número de envío
    /// debe ser menor que este valor.
    /// </summary>
    public const long DispatchSequenceSpan = 1_000_000;
}

/// <summary>
/// Lector tolerante de <c>ServiceOrderSent</c>: XMS solo tipa lo que el núcleo usa (la versión del cuerpo y el envío); la foto del
/// expediente, la solicitud y la orden viajan tal cual hasta el adaptador, que es quien la traduce (ACL). Lo desconocido se ignora.
/// </summary>
public sealed record ServiceOrderSent : IIntegrationEvent
{
    /// <summary>Versión del cuerpo.</summary>
    public int SchemaVersion { get; init; }

    /// <summary>Instante del envío.</summary>
    public DateTimeOffset? OccurredAt { get; init; }

    /// <summary>Foto del expediente tras el envío.</summary>
    public JsonElement? Job { get; init; }

    /// <summary>La solicitud de la orden enviada; su <c>version</c> manda en la guardia de versión.</summary>
    public JsonElement? SentRequest { get; init; }

    /// <summary>La orden enviada: <c>id</c> es la orden de XMS y <c>code</c> el «Número ERP».</summary>
    public JsonElement? SentOrder { get; init; }

    /// <summary>El envío: número dentro de la orden, sistema destino y envío al que sustituye. Sin él, el mensaje no es de nadie.</summary>
    public ServiceOrderDispatch? Dispatch { get; init; }

    /// <summary>
    /// La foto como la ve el adaptador (camelCase, la forma del AsyncAPI de SIL), sin el correo de quien transfirió: la foto se guarda con el
    /// envío para poder anularlo, y la anulación trae el correo de quien anula.
    /// </summary>
    public JsonElement Photo() => JsonSerializer.SerializeToElement(
        this with { Dispatch = Dispatch is null ? null : Dispatch with { SenderEmail = null } }, IntegrationMessageRegistry.SerializerOptions);
}

/// <summary>El envío de la orden (AsyncAPI 0.8.0 de SIL, <c>dispatch</c>).</summary>
/// <param name="Sequence">Número del envío dentro de la orden: 1, 2, 3…</param>
/// <param name="TargetSystem">Sistema destino del registro de sistemas de MDM.</param>
/// <param name="ReplacesDispatchId">Envío al que sustituye un reintento; nulo en el primero.</param>
public sealed record ServiceOrderDispatch(int Sequence, DispatchTargetSystem? TargetSystem, Guid? ReplacesDispatchId)
{
    /// <summary>Correo registrado del usuario que transfirió la orden en SIL; opcional. Es un dato personal: no entra en la foto.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SenderEmail { get; init; }
}

/// <summary>El sistema destino por su código y su id en el registro de sistemas de MDM.</summary>
/// <param name="Code">Código (<c>LOGAWARE_TMS</c>).</param>
/// <param name="MdmReferenceId">Id en MDM.</param>
public sealed record DispatchTargetSystem(string? Code, Guid MdmReferenceId);

/// <summary>Lectura segura de propiedades simples de la foto: lo ausente o de otro tipo es <c>null</c>, nunca una excepción.</summary>
public static class ServiceOrderSentPhoto
{
    /// <summary>El texto de <paramref name="name"/> en <paramref name="node"/>, o <c>null</c>.</summary>
    public static string? Text(JsonElement? node, string name) =>
        Property(node, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    /// <summary>El entero de <paramref name="name"/> en <paramref name="node"/>, o <c>null</c>.</summary>
    public static long? Number(JsonElement? node, string name) =>
        Property(node, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out var number) ? number : null;

    private static JsonElement? Property(JsonElement? node, string name) =>
        node is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(name, out var value) ? value : null;
}
