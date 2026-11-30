using System.Text.Json;
using Unimar.Xms.Application.Orders;

namespace Unimar.Xms.Presentation.IntegrationTest.E2E;

/// <summary>Un evento de SIL listo para publicar: tipo CloudEvents, clave, cuerpo y localizador.</summary>
/// <param name="Type">ce_type.</param>
/// <param name="Key">Clave del mensaje (id de la orden).</param>
/// <param name="Body">Cuerpo JSON, o texto inválido para un mensaje envenenado.</param>
public sealed record SilEvent(string Type, string Key, string Body)
{
    public Guid? MessageId { get; init; }

    public string? TransactionId { get; init; }
}

/// <summary>
/// Las semillas del broker (Incremento 1): todos los casos que un adaptador debe resolver. Las mismas formas las publica
/// <c>scripts/dev-infra/semillas/sembrar-eco.sh</c> en el entorno local.
/// </summary>
public static class Seeds
{
    public static string NewOrderId() => $"ORD-{Guid.NewGuid():N}";

    public static SilEvent Issued(string order, long version, string mode = "accept") =>
        new(SilOrderSubscriptions.IssuedType, order, Body(order, version, mode));

    public static SilEvent Cancelled(string order, long version) =>
        new(SilOrderSubscriptions.CancelledType, order, Body(order, version, "accept"));

    public static SilEvent Poison(string order) => new(SilOrderSubscriptions.IssuedType, order, "{esto no es json");

    public static SilEvent Foreign(string order) => new("sil.solicitud.otra-cosa", order, Body(order, 1, "accept"));

    private static string Body(string order, long version, string mode) => JsonSerializer.Serialize(new
    {
        orderId = order,
        version,
        erpCodigo = "ERP-" + order[^8..],
        data = new { echo = new { mode } },
    });
}
