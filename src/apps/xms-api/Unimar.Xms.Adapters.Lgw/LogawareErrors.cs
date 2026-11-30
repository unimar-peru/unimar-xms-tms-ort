namespace Unimar.Xms.Adapters.Lgw;

/// <summary>
/// LOGAWARE no está disponible o no se pudo obtener sesión: corte, tiempo agotado, 5xx, 429, error de autenticación que
/// persiste tras volver a autenticarse, o inicio de sesión rechazado. Es un fallo de infraestructura, no de la orden. El
/// mensaje nunca lleva credenciales, tokens ni cuerpos de la respuesta.
/// </summary>
public sealed class LogawareUnavailableException : Exception
{
    /// <summary>Crea la excepción con el motivo (sin datos sensibles) y la causa técnica.</summary>
    public LogawareUnavailableException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>LOGAWARE respondió algo que no se puede interpretar (cuerpo que no es JSON o sin la forma esperada): fallo de la orden.</summary>
public sealed class LogawareProtocolException : Exception
{
    /// <summary>Crea la excepción con el motivo (sin cuerpos de la respuesta).</summary>
    public LogawareProtocolException(string message)
        : base(message)
    {
    }
}
