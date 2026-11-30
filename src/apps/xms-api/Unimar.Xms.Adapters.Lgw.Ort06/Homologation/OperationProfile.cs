using System.Text.Json.Serialization;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

/// <summary>Clase de carga que SIL declara en la orden: de ella depende la plantilla de tramos (D-052).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CargoClass>))]
public enum CargoClass
{
    /// <summary>La orden no declara ninguna clase de carga que el adaptador reconozca.</summary>
    Unspecified = 0,

    /// <summary>Contenedores a mover (una línea por tipo ISO).</summary>
    Containers = 1,
}

/// <summary>Códigos de <c>tipoOperacion</c> de SIL que el adaptador conoce.</summary>
public static class OperationTypes
{
    /// <summary>Exportación.</summary>
    public const string Export = "EXPO";
}

/// <summary>
/// Lo que decide la plantilla de tramos: el tipo de operación de SIL (normalizado a mayúsculas) y la clase de carga. Viaja dentro
/// de la <see cref="HomologatedOrder"/>, que es el objetivo de la selección por Factory (D-052).
/// </summary>
/// <param name="OperationType">Tipo de operación de SIL, en mayúsculas; <c>null</c> si no vino.</param>
/// <param name="Cargo">Clase de carga.</param>
public sealed record OperationProfile(string? OperationType, CargoClass Cargo)
{
    /// <summary>Texto para los mensajes de rechazo: el tipo y, si hace falta, la clase de carga.</summary>
    public string Describe() => $"«{Validation.QuotedValue.Of(OperationType)}» con carga {Cargo}";
}

/// <summary>
/// Los predicados de las plantillas, en un solo lugar: los usa la fuente de reglas de la Factory y la guarda temprana de la
/// validación, de modo que ambas no pueden discrepar (una prueba de paridad lo comprueba).
/// </summary>
public static class RoutePredicates
{
    /// <summary>Exportación con contenedores: la plantilla de embarque de contenedores.</summary>
    public static bool IsContainerExport(OperationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return string.Equals(profile.OperationType, OperationTypes.Export, StringComparison.Ordinal) && profile.Cargo == CargoClass.Containers;
    }

    /// <summary>Si alguna plantilla atiende el perfil; la validación temprana lo usa para rechazar antes de consultar nada.</summary>
    public static bool IsSupported(OperationProfile profile) => IsContainerExport(profile);
}
