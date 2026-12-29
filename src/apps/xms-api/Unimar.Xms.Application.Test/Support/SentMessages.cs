using System.Text.Json;
using Unimar.Shells.Net.Messaging;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;

namespace Unimar.Xms.Application.Test.Support;

/// <summary>Mensajes <see cref="ServiceOrderSent"/> mínimos para las pruebas del núcleo, con la forma del AsyncAPI 0.8.0 de SIL.</summary>
internal static class SentMessages
{
    public static readonly Guid TargetMdmId = Guid.Parse("0193b500-7c2e-7a10-8b3c-4d5e6f708501");

    public static ServiceOrderSent Sent(SentSpec? spec = null)
    {
        var (orderId, requestVersion, sequence) = (spec?.OrderId ?? "ORD-1", spec?.RequestVersion ?? 1, spec?.Sequence ?? 1);
        var (target, code, extra) = spec is null ? (AdapterCatalog.EchoTestSystem, "ERP-1", string.Empty) : (spec.Target, spec.Code, spec.Extra);
        var codeJson = code is null ? "null" : $"\"{code}\"";
        var sender = spec?.SenderEmail is { } email ? $",\"senderEmail\":{email}" : string.Empty;
        var dispatch = target is null ? "null" : $$"""{"sequence":{{sequence}},"targetSystem":{"code":"{{target}}","mdmReferenceId":"{{TargetMdmId}}"},"replacesDispatchId":null{{sender}}}""";
        var json = $$"""
            {"schemaVersion":1,"occurredAt":"2026-11-24T10:42:10-05:00","job":{"id":"0193a0c4-2b7d-7e51-8a64-1f2e3d4c5b6a","code":"EXP-1"{{extra}}},
             "sentRequest":{"code":"SOL-1","version":{{requestVersion}}},"sentOrder":{"id":"{{orderId}}","code":{{codeJson}}},"dispatch":{{dispatch}}}
            """;
        return JsonSerializer.Deserialize<ServiceOrderSent>(json, IntegrationMessageRegistry.SerializerOptions)!;
    }
}

/// <summary>Lo que cambia de un mensaje de prueba a otro.</summary>
internal sealed record SentSpec
{
    public string OrderId { get; init; } = "ORD-1";

    public int RequestVersion { get; init; } = 1;

    public int Sequence { get; init; } = 1;

    public string? Target { get; init; } = AdapterCatalog.EchoTestSystem;

    public string? Code { get; init; } = "ERP-1";

    public string Extra { get; init; } = string.Empty;

    /// <summary>El JSON de <c>dispatch.senderEmail</c>, con sus comillas; nulo, el campo no va.</summary>
    public string? SenderEmail { get; init; }
}
