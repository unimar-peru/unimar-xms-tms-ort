using System.Text.Json;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>
/// Interpreta la respuesta HTTP de LOGAWARE: por código y, para refinar o decidir los casos ambiguos, por el texto de los
/// errores contra el <see cref="LogawareErrorCatalog"/> (B-08). El sobre real de las APIs (Swagger y prueba en vivo del
/// 2026-12-18) es <c>{"errors": ["…"], "data": …, "isSuccess": true}</c>, y un 400 trae <c>{"errors": […], "isSuccess": false}</c>.
/// Un 2xx es éxito solo si el cuerpo es un objeto con <c>isSuccess</c> verdadero; con <c>isSuccess</c> falso es un rechazo de
/// negocio con sus <c>errors</c>; sin <c>isSuccess</c> queda sin clasificar («ante la duda, falla técnica», D-038). Un lector
/// tolerante: solo lee <c>isSuccess</c>, <c>errors</c> y lo que el llamador pida del cuerpo.
/// </summary>
public sealed class LogawareReplyReader(LogawareErrorCatalog catalog)
{
    /// <summary>Código del rechazo de negocio sin motivo propio.</summary>
    public const string Rejected = "lgw.rejected";

    /// <summary>Interpreta la respuesta.</summary>
    public LogawareReply Read(RawReply raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        var (body, messages) = Parse(raw.Body);
        var kind = raw.IsSuccess ? SuccessKind(body) : StatusKind(raw.Status);
        if (kind is ReplyKind.Success)
        {
            return new LogawareReply(kind, raw.Status, string.Empty, [], body);
        }

        return Refine(new LogawareReply(kind, raw.Status, Rejected, messages, body));
    }

    private LogawareReply Refine(LogawareReply reply)
    {
        if (reply.Kind is ReplyKind.Authentication or ReplyKind.Unclassified)
        {
            return reply with { Code = reply.Kind is ReplyKind.Authentication ? "lgw.auth.expired" : "lgw.unclassified" };
        }

        return catalog.Match(reply.Messages) is { } rule ? reply with { Kind = rule.Kind, Code = rule.Code } : reply;
    }

    private static ReplyKind StatusKind(int status) => status switch
    {
        401 => ReplyKind.Authentication,
        400 or 409 or 422 => ReplyKind.Business,
        _ when IsTransientStatus(status) => ReplyKind.Transient,
        _ => ReplyKind.Unclassified,
    };

    private static bool IsTransientStatus(int status) => status is 403 or 404 or 408 or 429 or >= 500;

    private static ReplyKind SuccessKind(JsonElement? body)
    {
        if (body is not { ValueKind: JsonValueKind.Object } root)
        {
            return ReplyKind.Unclassified;
        }

        return root.TryGetProperty("isSuccess", out var outcome)
            ? outcome.ValueKind switch
            {
                JsonValueKind.True => ReplyKind.Success,
                JsonValueKind.False => ReplyKind.Business,
                _ => ReplyKind.Unclassified,
            }
            : ReplyKind.Unclassified;
    }

    private static (JsonElement? Body, IReadOnlyList<string> Messages) Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return (null, []);
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement.Clone();
            return (root, Messages(root));
        }
        catch (JsonException)
        {
            return (null, []);
        }
    }

    private static List<string> Messages(JsonElement root)
    {
        var messages = new List<string>();
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
        {
            messages.AddRange(errors.EnumerateArray().Select(MessageOf).Where(message => message.Length > 0));
        }

        return messages;
    }

    private static string MessageOf(JsonElement error) => error.ValueKind switch
    {
        JsonValueKind.String => error.GetString()!.Trim(),
        JsonValueKind.Object => ObjectMessage(error),
        _ => string.Empty,
    };

    private static string ObjectMessage(JsonElement error)
    {
        foreach (var name in new[] { "mensaje", "message", "descripcion", "error" })
        {
            if (error.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString()!.Trim();
            }
        }

        return string.Empty;
    }
}
