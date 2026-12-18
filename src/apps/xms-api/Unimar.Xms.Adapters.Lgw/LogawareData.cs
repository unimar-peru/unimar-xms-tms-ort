using System.Text.Json;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>
/// Lectura tolerante de <c>data</c> del sobre de LOGAWARE. En la prueba en vivo del 2026-12-18 las consultas de maestros
/// (CLI-01, PRO-01) devuelven <c>data</c> como <b>lista</b> (vacía si no hay coincidencias); el Swagger declara un objeto para
/// CLI-01. Se aceptan las dos formas.
/// </summary>
internal static class LogawareData
{
    /// <summary>Los elementos de <c>data</c>: los de la lista, el objeto como único elemento, o ninguno si falta o es nulo.</summary>
    public static IReadOnlyList<JsonElement> Items(JsonElement? body)
    {
        if (body is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("data", out var data))
        {
            return [];
        }

        return data.ValueKind switch
        {
            JsonValueKind.Array => [.. data.EnumerateArray()],
            JsonValueKind.Object => [data],
            _ => [],
        };
    }
}
