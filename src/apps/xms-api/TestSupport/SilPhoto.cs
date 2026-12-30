using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Unimar.Xms.Application.Adapters;

namespace Unimar.Xms.TestSupport;

// Compartido por las pruebas del adaptador ORT-06 y las de extremo a extremo (enlazado desde cada .csproj): la foto de SIL se arma una sola vez.

/// <summary>Lo que distingue un <c>ServiceOrderSent</c> de prueba.</summary>
public sealed record SilPhotoSpec
{
    public required string OrderId { get; init; }

    public string? Erp { get; init; }

    public long RequestVersion { get; init; } = 1;

    public int Sequence { get; init; } = 1;

    public string Target { get; init; } = AdapterCatalog.LogawareTms;

    /// <summary>El correo de quien transfiere (<c>dispatch.senderEmail</c>); nulo, el evento no lo trae.</summary>
    public string? SenderEmail { get; init; } = SilPhoto.SenderEmail;

    /// <summary>Los datos de la orden en el modelo interno de ORT-06 (la sección 1 del contrato), que se vuelcan a la foto; nulo, sin datos.</summary>
    public JsonObject? Order { get; init; }

    /// <summary>Propiedades extra de <c>sentOrder</c> (el modo del eco).</summary>
    public JsonObject? SentOrderExtra { get; init; }
}

/// <summary>
/// Arma un <c>ServiceOrderSent</c> (AsyncAPI 0.8.0 de SIL) desde el modelo interno de ORT-06: el camino inverso de
/// <c>ServiceOrderSentReader</c> (tabla de verdad del contrato de LGW-ORT-06 §6). El código del cliente y el transportista terrestre son
/// propuesta a SIL (D-061) y solo van si el modelo interno los trae. Lo que la foto de SIL no lleva (contacto, peso,
/// volumen, temperatura, retiro del vacío e ingreso a puerto) se pierde, como en la realidad.
/// </summary>
public static class SilPhoto
{
    /// <summary>El correo de quien transfiere en las órdenes de prueba.</summary>
    public const string SenderEmail = "operador@unimar.example";

    /// <summary>El correo de quien anula en las anulaciones de prueba; no sale de la foto.</summary>
    public const string CancellerEmail = "anulador@unimar.example";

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

        var photo = new JsonObject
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
        if (spec.SenderEmail is { } email)
        {
            photo["dispatch"]!["senderEmail"] = email;
        }

        return photo;
    }

    /// <summary>Un id de expediente estable por orden: las versiones de la misma orden caen en la misma partición.</summary>
    public static string JobId(string order) => new Guid(MD5.HashData(Encoding.UTF8.GetBytes(order))).ToString("D");

    private static JsonObject Job(string order, JsonObject data) => new()
    {
        ["id"] = JobId(order),
        ["code"] = Text(data, "expediente"),
        ["operationType"] = Text(data, "tipoOperacion"),
        ["shipmentType"] = Code(Text(data, "tipoEmbarque")),
        ["bookingNumber"] = Text(data, "booking"),
        ["site"] = Code(Text(data, "centroCosto")),
        ["customer"] = Party(data["cliente"], "Cliente"),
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
        ["emptyContainerDepot"] = Text(data["ubicaciones"], "depositoTemporalNombre") is { } depot ? Place("DEPOSITO", null, depot) : null,
        ["emptyContainerDepotAddress"] = ChosenAddress(data["ubicaciones"]),
        ["fillingPlace"] = Place(Text(data["ubicaciones"], "planta"), Text(data["ubicaciones"], "plantaId")),
        ["fillingAt"] = data["citas"]?["llenado"]?["inicio"]?.DeepClone(),
        ["observations"] = data["notas"]?.DeepClone(),
        // D-061: el transportista terrestre es propuesta a SIL; solo va si el modelo interno lo trae.
        ["carrier"] = Party(data["transportista"], "Transportista"),
    };

    // La dirección elegida del depósito; sin dirección en el modelo interno, solo su código.
    private static JsonObject? ChosenAddress(JsonNode? places)
    {
        var address = Place(Text(places, "depositoTemporal"), Text(places, "depositoTemporalId"));
        if (address is not null && Text(places, "depositoTemporalDireccion") is { } line)
        {
            address["addressLine1"] = line;
            address["ubigeo"] = Text(places, "depositoTemporalUbigeo");
        }

        return address;
    }

    // Un tercero como lo enviaría SIL: el código (propuesta, D-061) solo si el modelo interno lo trae, y el RUC como identificador tributario.
    private static JsonObject? Party(JsonNode? party, string name)
    {
        if (party is null)
        {
            return null;
        }

        var photo = new JsonObject { ["name"] = name };
        if (Text(party, "codigo") is { } code)
        {
            photo["code"] = code;
        }

        if (Text(party, "ruc") is { } ruc)
        {
            photo["taxIdentifier"] = new JsonObject { ["type"] = "PE-RUC", ["number"] = ruc, ["countryCode"] = "PE" };
        }

        return photo;
    }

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
                ["productType"] = Code(Text(data, "categoriaCarga"), Text(data, "categoriaCargaNombre")),
                ["product"] = Code(Text(data, "tipoCarga"), Text(data, "tipoCargaNombre")),
                ["dangerousGoodsDivisionCodes"] = new JsonArray(),
            });
        }

        return groups;
    }

    private static JsonObject? Code(string? code, string? name = null) =>
        code is null ? null : new JsonObject { ["code"] = code, ["name"] = name ?? code };

    // Un lugar siempre lleva su id de MDM, como en SIL; si el modelo interno no lo trae, uno estable por código que XMS no tiene proyectado.
    private static JsonObject? Place(string? code, string? id, string? name = null)
    {
        var place = Code(code, name);
        if (place is not null)
        {
            place["mdmReferenceId"] = id ?? JobId("lugar/" + code);
        }

        return place;
    }

    private static JsonObject? Named(JsonNode? name) => name is null ? null : new JsonObject { ["code"] = "X", ["name"] = name.DeepClone() };

    private static string? Text(JsonNode? node, string name) =>
        node?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>Serializa como lo haría SIL.</summary>
    public static string Json(JsonObject photo) => photo.ToJsonString(new JsonSerializerOptions());
}
