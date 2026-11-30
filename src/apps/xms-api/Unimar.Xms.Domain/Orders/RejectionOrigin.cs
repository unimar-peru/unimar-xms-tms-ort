namespace Unimar.Xms.Domain.Orders;

/// <summary>
/// De dónde viene el rechazo de una orden: SIL distingue «falta un dato» (XMS) de «el tercero rechazó» (proveedor). Valores
/// cerrados; el nombre en el contrato de salida lo da <see cref="RejectionOrigins.Wire"/>.
/// </summary>
public enum RejectionOrigin
{
    /// <summary>XMS rechazó la orden en la validación previa, sin consultar ni llamar a nadie.</summary>
    XmsValidation = 0,

    /// <summary>XMS rechazó la orden porque falta una equivalencia o un dato de lugar.</summary>
    XmsHomologation = 1,

    /// <summary>El tercero (por ejemplo LOGAWARE) rechazó la orden.</summary>
    Provider = 2,
}

/// <summary>Nombres de <see cref="RejectionOrigin"/> en el contrato de salida (JSON).</summary>
public static class RejectionOrigins
{
    /// <summary>Nombre estable del origen: <c>xms-validation</c>, <c>xms-homologation</c> o <c>provider</c>.</summary>
    public static string Wire(this RejectionOrigin origin) => origin switch
    {
        RejectionOrigin.XmsValidation => "xms-validation",
        RejectionOrigin.XmsHomologation => "xms-homologation",
        RejectionOrigin.Provider => "provider",
        _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, "Origen de rechazo desconocido."),
    };
}
