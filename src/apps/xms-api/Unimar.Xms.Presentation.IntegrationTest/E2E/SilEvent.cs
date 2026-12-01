using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;

namespace Unimar.Xms.Presentation.IntegrationTest.E2E;

/// <summary>Un evento de SIL listo para publicar: tipo CloudEvents, clave, cuerpo y localizador.</summary>
/// <param name="Type">ce_type.</param>
/// <param name="Key">Clave del mensaje (id del expediente; en estas pruebas, la orden).</param>
/// <param name="Body">Cuerpo JSON, o texto inválido para un mensaje envenenado.</param>
public sealed record SilEvent(string Type, string Key, string Body)
{
    /// <summary>El <c>ce_id</c>: el id del envío (el <c>dispatchId</c> del acuse). Siempre fijo, para poder leer su acuse.</summary>
    public Guid MessageId { get; init; } = Guid.NewGuid();

    public string? TransactionId { get; init; }
}

/// <summary>
/// Las semillas del broker (Incremento 1): todos los casos que un adaptador debe resolver, con la forma de <c>ServiceOrderSent</c> de SIL
/// (D-055). Las mismas formas las publica <c>scripts/dev-infra/semillas/sembrar-eco.sh</c> en el entorno local.
/// </summary>
public static class Seeds
{
    public static string NewOrderId() => $"ORD-{Guid.NewGuid():N}";

    /// <summary>La versión comparable que XMS guarda para la versión <paramref name="version"/> de la solicitud en su primer envío.</summary>
    public static long Version(long version) => (version * ServiceOrderSentContract.DispatchSequenceSpan) + 1;

    public static SilEvent Issued(string order, long version, string mode = "accept") =>
        new(ServiceOrderSentContract.EventType, order, Body(order, version, mode));

    public static SilEvent Poison(string order) => new(ServiceOrderSentContract.EventType, order, "{esto no es json");

    public static SilEvent Foreign(string order) => new("sil.job.otra-cosa", order, Body(order, 1, "accept"));

    private static string Body(string order, long version, string mode) => SilPhoto.Build(new SilPhotoSpec
    {
        OrderId = order,
        Erp = "ERP-" + order[^8..],
        RequestVersion = version,
        Target = AdapterCatalog.EchoTestSystem,
        SentOrderExtra = new JsonObject { ["echo"] = new JsonObject { ["mode"] = mode } },
    }).ToJsonString();
}

/// <summary>Lo que distingue un <c>ServiceOrderSent</c> de prueba.</summary>
public sealed record SilPhotoSpec
{
    public required string OrderId { get; init; }

    public string? Erp { get; init; }

    public long RequestVersion { get; init; } = 1;

    public int Sequence { get; init; } = 1;

    public string Target { get; init; } = AdapterCatalog.LogawareTms;

    /// <summary>Los datos de la orden en el modelo interno de ORT-06 (la sección 1 del contrato), que se vuelcan a la foto; nulo, sin datos.</summary>
    public JsonObject? Order { get; init; }

    /// <summary>Propiedades extra de <c>sentOrder</c> (el modo del eco).</summary>
    public JsonObject? SentOrderExtra { get; init; }
}

/// <summary>
/// Arma un <c>ServiceOrderSent</c> (AsyncAPI 0.8.0 de SIL) desde el modelo interno de ORT-06: el camino inverso de
/// <c>ServiceOrderSentReader</c> (tabla de verdad del contrato de LGW-ORT-06 §6). Lo que la foto de SIL no lleva (contacto, peso,
/// volumen, temperatura, retiro del vacío e ingreso a puerto) se pierde, como en la realidad.
/// </summary>
public static class SilPhoto
{
    public static JsonObject Build(SilPhotoSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var data = spec.Order ?? new JsonObject();
        var sentOrder = new JsonObject
        {
            ["id"] = spec.OrderId,
            ["code"] = spec.Erp,
            ["status"] = "SENT_TO_TMS",
            ["service"] = new JsonObject { ["categoryCode"] = "TRANSPORT", ["code"] = "TRA-001", ["unitCode"] = Text(data, "unidad") ?? "CONTENEDOR" },
            ["transport"] = Transport(data),
        };
        foreach (var (name, value) in spec.SentOrderExtra ?? [])
        {
            sentOrder[name] = value?.DeepClone();
        }

        return new JsonObject
        {
            ["schemaVersion"] = 1,
            ["occurredAt"] = "2026-11-24T10:42:10-05:00",
            ["job"] = Job(spec.OrderId, data),
            ["sentRequest"] = new JsonObject { ["id"] = JobId(spec.OrderId + "/sol"), ["code"] = "SOL-1", ["version"] = spec.RequestVersion },
            ["sentOrder"] = sentOrder,
            ["dispatch"] = new JsonObject
            {
                ["sequence"] = spec.Sequence,
                ["targetSystem"] = new JsonObject { ["code"] = spec.Target, ["mdmReferenceId"] = "0193b500-7c2e-7a10-8b3c-4d5e6f708501" },
                ["replacesDispatchId"] = null,
            },
        };
    }

    /// <summary>Un id de expediente estable por orden: las versiones de la misma orden caen en la misma partición.</summary>
    public static string JobId(string order) => new Guid(MD5.HashData(Encoding.UTF8.GetBytes(order))).ToString("D");

    private static JsonObject Job(string order, JsonObject data) => new()
    {
        ["id"] = JobId(order),
        ["code"] = Text(data, "expediente"),
        ["operationType"] = Text(data, "tipoOperacion"),
        ["bookingNumber"] = Text(data, "booking"),
        ["site"] = Code(Text(data, "centroCosto")),
        ["customer"] = data["cliente"]?["ruc"] is { } ruc
            ? new JsonObject { ["code"] = "CLI-1", ["name"] = "Cliente", ["taxIdentifier"] = new JsonObject { ["type"] = "PE-RUC", ["number"] = ruc.DeepClone(), ["countryCode"] = "PE" } }
            : null,
        ["carrier"] = Named(data["maritimo"]?["naviera"]),
        ["vessel"] = Named(data["maritimo"]?["nave"]),
        ["voyage"] = data["maritimo"]?["viaje"] is { } voyage ? new JsonObject { ["number"] = voyage.DeepClone(), ["portCalls"] = new JsonArray() } : null,
        ["portOfLoading"] = Code(Text(data["maritimo"], "pol")),
        ["portInstitution"] = Code(Text(data["ubicaciones"], "terminal")),
        ["portOfDischarge"] = Code(Text(data["maritimo"], "pod")),
        ["cutOff"] = data["citas"]?["cutOff"]?.DeepClone(),
        ["sailing"] = data["maritimo"]?["etd"]?.DeepClone(),
        ["containerGroups"] = Groups(data),
        ["documents"] = data["reefer"]?["cartaTemperatura"]?.GetValue<bool>() == true
            ? new JsonArray(new JsonObject { ["type"] = "TEMPERATURE_LETTER", ["version"] = 1, ["status"] = "CURRENT" })
            : new JsonArray(),
    };

    private static JsonObject Transport(JsonObject data) => new()
    {
        ["emptyContainerDepotAddress"] = Code(Text(data["ubicaciones"], "depositoTemporal")),
        ["fillingPlace"] = Code(Text(data["ubicaciones"], "planta")),
        ["fillingAt"] = data["citas"]?["llenado"]?["inicio"]?.DeepClone(),
        ["observations"] = data["notas"]?.DeepClone(),
    };

    private static JsonArray Groups(JsonObject data)
    {
        var groups = new JsonArray();
        var position = 0;
        foreach (var line in data["contenedores"]?.AsArray() ?? [])
        {
            var iso = Text(line, "tipoIso") ?? string.Empty;
            groups.Add(new JsonObject
            {
                ["position"] = ++position,
                ["status"] = "CURRENT",
                ["containerCount"] = line?["cantidad"]?.DeepClone(),
                ["containerSize"] = Code(iso.Length >= 2 ? iso[..2] : iso),
                ["containerType"] = Code(iso.Length > 2 ? iso[2..] : null),
                ["productType"] = Code(Text(data, "categoriaCarga")),
                ["dangerousGoodsDivisionCodes"] = new JsonArray(),
            });
        }

        return groups;
    }

    private static JsonObject? Code(string? code) => code is null ? null : new JsonObject { ["code"] = code, ["name"] = code };

    private static JsonObject? Named(JsonNode? name) => name is null ? null : new JsonObject { ["code"] = "X", ["name"] = name.DeepClone() };

    private static string? Text(JsonNode? node, string name) =>
        node?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>Serializa como lo haría SIL.</summary>
    public static string Json(JsonObject photo) => photo.ToJsonString(new JsonSerializerOptions());
}
