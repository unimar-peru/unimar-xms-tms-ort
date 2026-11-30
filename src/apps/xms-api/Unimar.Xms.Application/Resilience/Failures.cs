using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Resilience;

/// <summary>
/// El tercero no está disponible (corte, tiempo agotado, 5xx). Es un fallo de infraestructura, no de la orden: no cuenta
/// contra el techo de reintentos de la orden (D-008) y alimenta el circuit breaker del adaptador (el de <c>Unimar.Shells.Net.Resilience</c>, D-045).
/// </summary>
public sealed class ProviderUnavailableException : Exception
{
    /// <summary>Crea la excepción con el adaptador afectado y la causa.</summary>
    public ProviderUnavailableException(AdapterCode adapter, Exception? inner = null)
        : base($"El tercero de {adapter} no está disponible.", inner)
    {
        Adapter = adapter;
    }

    /// <summary>Adaptador afectado.</summary>
    public AdapterCode Adapter { get; }
}

/// <summary>
/// La orden no se puede procesar nunca, por más que se reintente (mensaje mal formado, adaptador inexistente). Va
/// directo a la DLQ sin consumir reintentos.
/// </summary>
public sealed class PermanentOrderException : Exception
{
    /// <summary>Crea la excepción con el motivo y, si lo hay, la causa.</summary>
    public PermanentOrderException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}
