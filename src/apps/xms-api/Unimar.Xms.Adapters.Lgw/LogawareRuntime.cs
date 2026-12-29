using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>Lo que necesita armar las llamadas a LOGAWARE de un adaptador: su configuración, plazo, reloj, secretos y catálogo.</summary>
/// <param name="Adapter">Adaptador de LOGAWARE que origina las llamadas (<c>LGW-ORT-06</c>).</param>
/// <param name="Options">Configuración común validada.</param>
/// <param name="CallTimeout">Plazo de cada llamada HTTP.</param>
public sealed record LogawareRuntime(AdapterCode Adapter, LogawareOptions Options, TimeSpan CallTimeout)
{
    /// <summary>Reloj; inyectable para comprimir el tiempo en las pruebas.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Resolvedor de las referencias de credenciales.</summary>
    public ISecretResolver Secrets { get; init; } = EnvironmentFileSecretResolver.Default;

    /// <summary>Catálogo de errores por texto (comunes más los del adaptador).</summary>
    public LogawareErrorCatalog Catalog { get; init; } = LogawareErrorCatalog.With([]);

    /// <summary>
    /// Circuit breaker del adaptador (D-010): cada llamada HTTP real a LOGAWARE (LO-01, CLI-01 sin caché, ORT-06) es una muestra;
    /// un acierto de caché no lo es. <c>null</c> deja las llamadas sin circuito (pruebas del transporte).
    /// </summary>
    public IKeyedCircuitBreaker? Breaker { get; init; }

    /// <summary>
    /// Limitador de llamadas del adaptador (D-033, D-045), el de la shell Resilience con la clave del adaptador. <c>null</c> deja las
    /// llamadas sin límite (pruebas del transporte).
    /// </summary>
    public ICallRateLimiter? RateLimiter { get; init; }

    /// <summary>Pausa del limitador por un 429 del tercero (<c>Retry-After</c>); normalmente la misma instancia que <see cref="RateLimiter"/>.</summary>
    public IRateLimitPause? RateLimitPause { get; init; }

    /// <summary>Cupo de llamadas por hora a LOGAWARE, compartido por LO-01, CLI-01, PRO-01 y ORT-06. <c>null</c> no cuenta (pruebas del transporte).</summary>
    public CallQuota? Quota { get; init; }

    /// <summary>Registro del transporte (esperas del limitador agotadas y pausas por 429); sin secretos ni datos personales.</summary>
    public ILogger Logger { get; init; } = NullLogger.Instance;

    /// <summary>Manejador HTTP; <c>null</c> usa uno de producción con reciclaje de conexiones. Lo reemplazan las pruebas.</summary>
    public HttpMessageHandler? Handler { get; init; }

    /// <summary>
    /// Las URL absolutas de LOGAWARE (API con su prefijo y LO-01) según <see cref="Options"/>. Se calculan al pedirlas, así que
    /// siguen a las opciones de esta instancia también tras un <c>with</c>; solo se piden con la configuración ya validada.
    /// </summary>
    public LogawareRoutes Routes => new(Options);
}
