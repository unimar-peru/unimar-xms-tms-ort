using System.Text.Json;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Application.Orders;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Translation;

/// <summary>Lee la orden homologada que dejó el paso «homologar» como <c>data</c> de la solicitud.</summary>
public static class HomologatedOrderReader
{
    /// <summary>La orden homologada, o <c>null</c> si <c>data</c> no la contiene.</summary>
    public static HomologatedOrder? Read(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            return request.Data is { ValueKind: JsonValueKind.Object } data ? data.Deserialize<HomologatedOrder>(Ort06OrderDataReader.Options) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
