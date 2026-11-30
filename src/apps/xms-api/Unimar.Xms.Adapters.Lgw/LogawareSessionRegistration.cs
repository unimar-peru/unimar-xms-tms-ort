using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Unimar.Shells.Net.Sessions;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Adapters.Lgw;

/// <summary>Alta en el contenedor de la sesión de LO-01 de un adaptador de LOGAWARE (shell Sessions 0.1.1, D-049).</summary>
public static class LogawareSessionRegistration
{
    /// <summary>
    /// Registra una sesión por adaptador con el código del adaptador como nombre (<c>session.name</c> en las métricas de la shell).
    /// La renovación sale de <c>Session</c> de <paramref name="options"/>; un valor inválido se deja al de la shell porque
    /// <see cref="LogawareConnection.Create(LogawareRuntime, IServiceProvider)"/> lo rechaza con su mensaje solo si el adaptador está encendido.
    /// El alta es idempotente por adaptador (como el resto de las altas de XMS; la shell lanza ante un nombre repetido). El contenedor es dueño del <c>Dispose</c> de la sesión.
    /// </summary>
    public static IServiceCollection AddLogawareSession(this IServiceCollection services, AdapterCode adapter, LogawareOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        services.TryAddSingleton<LogawareLoginBindings>();
        if (services.Any(d => d.IsKeyedService && d.ServiceType == typeof(ISessionTokenProvider) && Equals(d.ServiceKey, adapter.Value)))
        {
            return services;
        }

        return services.AddSessionTokenProvider<LogawareAuthenticator>(adapter.Value, session => session with
        {
            RenewAfter = options.Session.RenewAfter > TimeSpan.Zero ? options.Session.RenewAfter : session.RenewAfter,
            ExpiryMargin = options.Session.ExpiryMargin >= TimeSpan.Zero ? options.Session.ExpiryMargin : session.ExpiryMargin,
        });
    }
}
