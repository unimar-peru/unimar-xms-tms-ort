using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Input;

/// <summary>
/// Lee una cita como instante <b>con zona</b> (RFC 3339: <c>Z</c> o <c>±hh:mm</c>). Un texto sin offset o solo con fecha se
/// rechaza con <see cref="MissingOffsetException"/> en vez de interpretarse en la zona del servidor (H-01): el resultado no
/// depende de la zona del proceso. No usa expresiones regulares: la comprobación es un sufijo de longitud fija.
/// </summary>
public sealed class RequireOffsetConverter : JsonConverter<DateTimeOffset?>
{
    private const int NumericOffsetLength = 6;

    // RFC 3339: fecha, «T», hora (con o sin segundos y fracción) y offset. Un texto de solo hora o con otra forma no es una cita.
    private static readonly string[] Formats = ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", "yyyy-MM-dd'T'HH:mmK"];

    /// <inheritdoc />
    public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("La cita debe ser un texto con fecha, hora y zona.");
        }

        var text = reader.GetString()!;
        if (!HasOffset(text))
        {
            throw new MissingOffsetException();
        }

        return DateTimeOffset.TryParseExact(text.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant)
            ? instant
            : throw new JsonException("La cita no es un instante válido.");
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        if (value is { } instant)
        {
            writer.WriteStringValue(instant);
        }
        else
        {
            writer.WriteNullValue();
        }
    }

    private static bool HasOffset(string text)
    {
        var trimmed = text.AsSpan().Trim();
        if (trimmed.Length > 0 && trimmed[^1] == 'Z')
        {
            return true;
        }

        if (trimmed.Length < NumericOffsetLength)
        {
            return false;
        }

        var offset = trimmed[^NumericOffsetLength..];
        return offset[0] is '+' or '-' && offset[3] == ':'
            && char.IsAsciiDigit(offset[1]) && char.IsAsciiDigit(offset[2]) && char.IsAsciiDigit(offset[4]) && char.IsAsciiDigit(offset[5]);
    }
}

/// <summary>Una cita sin offset de zona; el lector la convierte en un rechazo con el campo (sin el valor recibido).</summary>
public sealed class MissingOffsetException : JsonException
{
    /// <summary>Crea la excepción con un mensaje fijo, sin eco del texto recibido.</summary>
    public MissingOffsetException()
        : base("La cita debe traer zona horaria (Z o ±hh:mm).")
    {
    }
}
