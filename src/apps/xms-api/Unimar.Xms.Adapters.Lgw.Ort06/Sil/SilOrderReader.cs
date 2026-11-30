using System.Text.Json;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Sil;

/// <summary>Lee <c>data</c> del evento de SIL a la forma propuesta (<see cref="SilOrderData"/>); lo ilegible es un rechazo, no una excepción.</summary>
public static class SilOrderReader
{
    /// <summary>Error de un <c>data</c> ausente o que no es la forma esperada.</summary>
    public static readonly Error Unreadable = new("ort06.data.unreadable", "Los datos de la orden no están presentes o no tienen la forma esperada.");

    /// <summary>Código del rechazo de una cita sin offset de zona (H-01); el campo va en <see cref="Error.Field"/>.</summary>
    public const string AppointmentOffsetCode = "ort06.appointment.offset.required";

    /// <summary>Opciones de lectura: tolerante con lo que no usa y con las mayúsculas.</summary>
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web);

    /// <summary>Los datos de la orden, o el error si no se pueden leer.</summary>
    public static Result<SilOrderData> Read(OrderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Data is not { ValueKind: JsonValueKind.Object } data)
        {
            return Result<SilOrderData>.Failure(Unreadable);
        }

        try
        {
            var parsed = data.Deserialize<SilOrderData>(Options);
            return parsed is null ? Result<SilOrderData>.Failure(Unreadable) : Result<SilOrderData>.Success(parsed);
        }
        catch (MissingOffsetException ex)
        {
            return Result<SilOrderData>.Failure(MissingOffset(ex.Path));
        }
        catch (JsonException)
        {
            return Result<SilOrderData>.Failure(Unreadable);
        }
    }

    private static Error MissingOffset(string? path)
    {
        var field = path is { Length: > 2 } && path.StartsWith("$.", StringComparison.Ordinal) ? path[2..] : null;
        return new Error(AppointmentOffsetCode, $"La cita «{field}» debe traer zona horaria (Z o ±hh:mm).", field);
    }
}
