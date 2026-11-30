namespace Unimar.Xms.Adapters.Lgw.Ort06;

/// <summary>
/// Reglas por texto propias de ORT-06 para el catálogo de errores (B-08): LOGAWARE no entrega catálogo de códigos. Son
/// <b>propuesta</b> y el único lugar que se ajusta cuando el Swagger o la operación real las corrijan.
/// </summary>
public static class Ort06ErrorRules
{
    /// <summary>Código del rechazo por una orden que ya está planificada: no se reintenta (R-02, CA-XMS-017).</summary>
    public const string AlreadyPlanned = "lgw.ort06.already_planned";

    /// <summary>Código del rechazo por un cliente que LOGAWARE no conoce.</summary>
    public const string CustomerNotFound = "lgw.ort06.customer_not_found";

    /// <summary>Las reglas, de la más específica a la más general; tienen prioridad sobre las comunes de LOGAWARE.</summary>
    public static IReadOnlyList<ErrorRule> Rules { get; } =
    [
        new(@"planificad", ReplyKind.Business, AlreadyPlanned),
        new(@"cliente.*(no existe|no se encontr|no registrad)|no existe.*cliente", ReplyKind.Business, CustomerNotFound),
    ];
}
