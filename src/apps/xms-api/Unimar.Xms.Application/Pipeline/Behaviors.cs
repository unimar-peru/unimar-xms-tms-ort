using System.Diagnostics;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Resilience;

namespace Unimar.Xms.Application.Pipeline;

/// <summary>
/// Traza de cada paso con el adaptador: una actividad <c>xms.pipeline.step</c> con <c>unimar.adapter.*</c> (D-044). Es el
/// mínimo que la shell no cubre: la etapa, la duración y los fallos los aportan <c>[StageAspect]</c> y <c>AopMetrics</c>
/// (<c>unimar.aop.duration</c> / <c>unimar.aop.failures</c>, <c>unimar.stage</c> en <c>Exception.Data</c>), pero ni el
/// aspecto ni las métricas admiten etiquetas dinámicas como el adaptador (propuesta aguas arriba en G-013). El error de un paso marca la
/// actividad y se relanza; la etapa ya la deja el aspecto en la excepción.
/// </summary>
public sealed class TelemetryBehavior : IPipelineBehavior
{
    /// <inheritdoc />
    public async Task<PipelineState> HandleAsync(StepContext context, Func<Task<PipelineState>> next, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        using var activity = XmsTelemetry.Source.StartActivity("xms.pipeline.step");
        AdapterAttributes.Apply(activity, context.State.Request.Adapter);
        activity?.SetTag("xms.pipeline.step", context.Step.Name);
        try
        {
            return await next().ConfigureAwait(false);
        }
        catch (Exception error)
        {
            activity?.SetStatus(ActivityStatusCode.Error, error.GetType().Name);
            throw;
        }
    }
}

/// <summary>
/// Protege con el circuit breaker del adaptador los pasos que llaman al tercero (D-010), salvo que el adaptador proteja él
/// mismo cada llamada HTTP real (<see cref="Adapters.AdapterComponents.OwnsCircuitBreaker"/>): un paso no es una llamada, y un
/// acierto de caché contaría como éxito y diluiría la proporción de fallos. Es un adaptador fino sobre
/// <see cref="IKeyedCircuitBreaker"/> (D-045): la clave es el código del adaptador y el plazo agotado sale como
/// <see cref="ProviderUnavailableException"/>, igual que antes.
/// </summary>
public sealed class CircuitBreakerBehavior(IKeyedCircuitBreaker breaker) : IPipelineBehavior
{
    /// <inheritdoc />
    public async Task<PipelineState> HandleAsync(StepContext context, Func<Task<PipelineState>> next, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        if (!context.Step.CallsProvider || context.Components.OwnsCircuitBreaker)
        {
            return await next().ConfigureAwait(false);
        }

        var adapter = context.State.Request.Adapter;
        try
        {
            return await breaker.ExecuteAsync(AdapterCircuitPolicy.KeyOf(adapter), _ => next(), cancellationToken).ConfigureAwait(false);
        }
        catch (CallTimeoutException error)
        {
            throw new ProviderUnavailableException(adapter, error);
        }
    }
}
