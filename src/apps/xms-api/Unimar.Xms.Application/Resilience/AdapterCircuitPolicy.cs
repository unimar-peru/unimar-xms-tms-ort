using Microsoft.Extensions.Options;
using Polly.Timeout;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Resilience;

/// <summary>
/// Lo propio de XMS sobre el interruptor por clave de <c>Unimar.Shells.Net.Resilience</c> (ADR-0216, D-045): la clave es el texto del
/// <see cref="AdapterCode"/> (<c>LGW-ORT-06</c>), los valores salen de <c>Xms:Adapters:{código}:CircuitBreaker</c> y de
/// <c>CallTimeout</c>, y solo cuenta como fallo la indisponibilidad del tercero y el plazo agotado. El estado sigue en memoria del
/// proceso (ADR-0216 D3): lo consume una sola réplica por adaptador, que impone el candado de líder (D-036).
/// </summary>
public static class AdapterCircuitPolicy
{
    /// <summary>
    /// <c>true</c> para <see cref="ProviderUnavailableException"/> y para el plazo agotado, que el interruptor entrega al clasificador como
    /// <see cref="TimeoutRejectedException"/> de Polly (llega transitivo con la shell; el paquete aún no ofrece otra forma de
    /// reconocerlo, G-014); un rechazo de negocio o funcional nunca abre el circuito.
    /// </summary>
    public static bool CountsAsFailure(string key, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception is ProviderUnavailableException or TimeoutRejectedException;
    }

    /// <summary>La clave del interruptor y del limitador de un adaptador: el texto de su código.</summary>
    public static string KeyOf(AdapterCode adapter)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        return adapter.Value;
    }
}

/// <summary>Da a cada clave del interruptor los valores de su adaptador (<see cref="AdapterSettings.CircuitBreaker"/> y <see cref="AdapterSettings.CallTimeout"/>).</summary>
public sealed class AdapterCircuitOptionsSource(AdapterSettingsCatalog settings) : IConfigureNamedOptions<KeyedCircuitBreakerOptions>
{
    /// <inheritdoc />
    public void Configure(string? name, KeyedCircuitBreakerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        var code = AdapterCode.Create(name);
        if (code.IsFailure)
        {
            return;
        }

        var configured = settings.For(code.Value);
        options.FailureRatio = configured.CircuitBreaker.FailureRatio;
        options.MinimumThroughput = configured.CircuitBreaker.MinimumThroughput;
        options.SamplingDuration = configured.CircuitBreaker.SamplingDuration;
        options.BreakDuration = configured.CircuitBreaker.BreakDuration;
        options.CallTimeout = configured.CallTimeout;
    }

    /// <inheritdoc />
    public void Configure(KeyedCircuitBreakerOptions options)
    {
    }
}
