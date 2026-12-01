using System.Text.Json.Nodes;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.TestSupport;

namespace Unimar.Xms.Presentation.IntegrationTest.E2E;

/// <summary>Un evento de SIL listo para publicar: tipo CloudEvents, clave, cuerpo y localizador.</summary>
/// <param name="Type">ce_type.</param>
/// <param name="Key">Clave del mensaje: el id del expediente (<c>job.id</c>), como la pone SIL.</param>
/// <param name="Body">Cuerpo JSON, o texto inválido para un mensaje envenenado.</param>
public sealed record SilEvent(string Type, string Key, string Body)
{
    /// <summary>El <c>ce_id</c>: el id del envío (el <c>dispatchId</c> del acuse). Siempre fijo, para poder leer su acuse.</summary>
    public Guid MessageId { get; init; } = Guid.NewGuid();

    public string? TransactionId { get; init; }

    /// <summary>La orden (<c>sentOrder.id</c>): con ella las pruebas leen su acuse y su DLQ.</summary>
    public string Order { get; init; } = Key;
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
        new(ServiceOrderSentContract.EventType, SilPhoto.JobId(order), Body(order, version, mode)) { Order = order };

    public static SilEvent Poison(string order) => new(ServiceOrderSentContract.EventType, SilPhoto.JobId(order), "{esto no es json") { Order = order };

    public static SilEvent Foreign(string order) => new("sil.job.otra-cosa", SilPhoto.JobId(order), Body(order, 1, "accept")) { Order = order };

    private static string Body(string order, long version, string mode) => SilPhoto.Build(new SilPhotoSpec
    {
        OrderId = order,
        Erp = "ERP-" + order[^8..],
        RequestVersion = version,
        Target = AdapterCatalog.EchoTestSystem,
        SentOrderExtra = new JsonObject { ["echo"] = new JsonObject { ["mode"] = mode } },
    }).ToJsonString();
}
