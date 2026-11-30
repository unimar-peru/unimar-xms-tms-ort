using Unimar.Xms.Application.Pipeline;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>
/// Clasifica los errores de la llamada a LOGAWARE (puerto «clasificar error»): la indisponibilidad es de infraestructura
/// (alimenta el circuit breaker, no cuenta contra el techo de la orden); lo que no se reconoce queda «sin clasificar» y se
/// reintenta en sitio: «ante la duda, falla técnica» (B-08). El rechazo de negocio no pasa por aquí: lo devuelve la pasarela
/// como resultado, con los errores de LOGAWARE.
/// </summary>
public sealed class LogawareErrorClassifier : IErrorClassifier
{
    /// <inheritdoc />
    public ErrorClass Classify(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error switch
        {
            LogawareUnavailableException => ErrorClass.Unavailable,
            _ => ErrorClass.Unclassified,
        };
    }
}
