using System.Text.Json;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>
/// Interpreta la respuesta HTTP de LOGAWARE: por código y, para refinar o decidir los casos ambiguos, por el texto de los
/// errores contra el <see cref="LogawareErrorCatalog"/> (B-08). Un lector tolerante: solo lee <c>resultado</c>, <c>errores</c>
/// y lo que el llamador pida del cuerpo.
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
        var kind = raw.IsSuccess ? SuccessKind(body, messages) : StatusKind(raw.Status);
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

    private static ReplyKind SuccessKind(JsonElement? body, IReadOnlyList<string> messages)
    {
        if (body is not { ValueKind: JsonValueKind.Object } root)
        {
            return ReplyKind.Unclassified;
        }

        var failed = messages.Count > 0 || (root.TryGetProperty("resultado", out var result) && IsFailure(result));
        return failed ? ReplyKind.Business : ReplyKind.Success;
    }

    private static bool IsFailure(JsonElement result) => result.ValueKind switch
    {
        JsonValueKind.False => true,
        JsonValueKind.String => result.GetString() is { } text
            && (text.Equals("error", StringComparison.OrdinalIgnoreCase) || text.Equals("false", StringComparison.OrdinalIgnoreCase)),
        _ => false,
    };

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
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("errores", out var errors) && errors.ValueKind == JsonValueKind.Array)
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
