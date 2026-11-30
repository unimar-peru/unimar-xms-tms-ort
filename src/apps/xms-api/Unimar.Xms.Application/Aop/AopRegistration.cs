using Microsoft.Extensions.DependencyInjection;
using Unimar.Shells.Net.Aop;
using Unimar.Shells.Net.Aop.DI;
using Unimar.Xms.Application.Pipeline;

namespace Unimar.Xms.Application.Aop;

/// <summary>
/// Cableado de los aspectos (ADR-0171 §2.2, D-043): <c>AddAop</c> registra <c>LoggerAspect</c> y cada paso de la tubería se
/// envuelve en un <c>DispatchProxy</c>. <c>Aop.DI</c> rechaza los proxies <c>Singleton</c>, así que los pasos son
/// <c>Transient</c>: no guardan estado (la tubería los resuelve una vez). El estado compartido (circuit breaker, limitador,
/// sesión, candado) sigue en singletons que son solo estado y no llevan aspectos.
/// </summary>
internal static class AopRegistration
{
    /// <summary>Registra los aspectos y los pasos de la tubería con proxy. Idempotente.</summary>
    public static IServiceCollection AddXmsAop(this IServiceCollection services)
    {
        if (services.Any(d => d.ServiceType == typeof(IPointCut)))
        {
            return services;
        }

        services.AddAop();
        AddStep<ValidateStep>(services);
        AddStep<HomologateStep>(services);
        AddStep<PrecheckStep>(services);
        AddStep<TranslateStep>(services);
        AddStep<CallProviderStep>(services);
        return services;
    }

    // El orden de registro es el orden de ejecución de la tubería.
    private static void AddStep<TStep>(IServiceCollection services)
        where TStep : class, IPipelineStep =>
        services.AddAopProxy<IPipelineStep, TStep>(ServiceLifetime.Transient);
}
