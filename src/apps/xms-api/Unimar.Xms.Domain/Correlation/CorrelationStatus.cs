namespace Unimar.Xms.Domain.Correlation;

/// <summary>Estado de la orden desde el punto de vista de XMS.</summary>
public enum CorrelationStatus
{
    /// <summary>
    /// La versión está «en curso»: XMS la reservó (guardia de versión) y aún no hay resultado. Esta fila queda confirmada ANTES de
    /// llamar al tercero (D-027); si el proceso cae durante la llamada, la fila queda huérfana y la reentrega la retoma.
    /// </summary>
    Received = 0,

    /// <summary>El tercero aceptó la orden y devolvió su número.</summary>
    Accepted = 1,

    /// <summary>El tercero o la validación rechazaron la orden.</summary>
    Rejected = 2,

    /// <summary>
    /// El tercero anuló la versión aceptada a pedido de SIL (D-058; estado «Anulada» de la historia funcional XMS-001 §10.2). La ORT
    /// se conserva para la trazabilidad; el resultado de cada petición sigue guardado por clave en <c>Cancellations</c>.
    /// </summary>
    Cancelled = 3,
}
