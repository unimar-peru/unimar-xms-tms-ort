using System.Text.Json;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Input;

/// <summary>
/// Lee el modelo interno de ORT-06 (<see cref="Ort06OrderData"/>) que el paso «validar» deja como <c>data</c> de la solicitud tras traducir
/// la foto de SIL (<see cref="ServiceOrderSentReader"/>); lo ilegible es un rechazo, no una excepción.
/// </summary>
public static class Ort06OrderDataReader
{
    /// <summary>Error de un <c>data</c> ausente o que no es la forma esperada.</summary>
    public static readonly Error Unreadable = new("ort06.data.unreadable", "Los datos de la orden no están presentes o no tienen la forma esperada.");

    /// <summary>Código del rechazo de una cita sin offset de zona (H-01); el campo va en <see cref="Error.Field"/>.</summary>
    public const string AppointmentOffsetCode = "ort06.appointment.offset.required";

    /// <summary>Opciones de lectura: tolerante con lo que no usa y con las mayúsculas.</summary>
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web);

    /// <summary>El modelo interno como <c>data</c> de la solicitud.</summary>
    public static JsonElement Serialize(Ort06OrderData data) => JsonSerializer.SerializeToElement(data, Options);

    /// <summary>Los datos de la orden, o el error si no se pueden leer.</summary>
    public static Result<Ort06OrderData> Read(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Data is not { ValueKind: JsonValueKind.Object } data)
        {
            return Result<Ort06OrderData>.Failure(Unreadable);
        }

        try
        {
            var parsed = data.Deserialize<Ort06OrderData>(Options);
            return parsed is null ? Result<Ort06OrderData>.Failure(Unreadable) : Result<Ort06OrderData>.Success(parsed);
        }
        catch (MissingOffsetException ex)
        {
            return Result<Ort06OrderData>.Failure(MissingOffset(ex.Path));
        }
        catch (JsonException)
        {
            return Result<Ort06OrderData>.Failure(Unreadable);
        }
    }

    /// <summary>El rechazo de un instante sin zona, con el campo.</summary>
    public static Error MissingOffset(string? path)
    {
        var field = path is { Length: > 2 } && path.StartsWith("$.", StringComparison.Ordinal) ? path[2..] : null;
        return new Error(AppointmentOffsetCode, $"La cita «{field}» debe traer zona horaria (Z o ±hh:mm).", field);
    }
}
