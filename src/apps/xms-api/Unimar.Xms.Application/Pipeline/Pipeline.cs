using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Resilience;

namespace Unimar.Xms.Application.Pipeline;

/// <summary>Estado que viaja por la tubería: la solicitud, la llamada traducida y, cuando existe, el desenlace.</summary>
/// <param name="Request">Solicitud vigente (la homologación puede reemplazarla).</param>
/// <param name="Call">Llamada traducida al tercero.</param>
/// <param name="Outcome">Desenlace; cuando existe, la tubería termina.</param>
public sealed record PipelineState(OrderRequest Request, ProviderCall? Call = null, IOrderOutcome? Outcome = null)
{
    /// <summary>Si ya hay desenlace.</summary>
    public bool Finished => Outcome is not null;
}

/// <summary>Un paso de la tubería: validar y homologar, traducir, llamar. Cada uno, tras su puerto.</summary>
public interface IPipelineStep
{
    /// <summary>Nombre estable del paso (traza y métrica).</summary>
    string Name { get; }

    /// <summary>Si el paso llama al tercero (lo protege el circuit breaker).</summary>
    bool CallsProvider { get; }

    /// <summary>Ejecuta el paso.</summary>
    Task<PipelineState> ExecuteAsync(PipelineState state, AdapterComponents components, CancellationToken cancellationToken);
}

/// <summary>Contexto de un paso para los comportamientos transversales.</summary>
/// <param name="Step">Paso en curso.</param>
/// <param name="State">Estado de entrada.</param>
/// <param name="Components">Piezas del adaptador.</param>
public sealed record StepContext(IPipelineStep Step, PipelineState State, AdapterComponents Components);

/// <summary>
/// Comportamiento transversal que envuelve cada paso (Decorator): telemetría, circuit breaker, registro. El primero
/// registrado es el más externo.
/// </summary>
public interface IPipelineBehavior
{
    /// <summary>Envuelve la ejecución de un paso; <paramref name="next"/> ejecuta el siguiente comportamiento o el paso.</summary>
    Task<PipelineState> HandleAsync(StepContext context, Func<Task<PipelineState>> next, CancellationToken cancellationToken);
}

/// <summary>Ejecuta los pasos en orden, cada uno envuelto por los comportamientos, hasta que haya desenlace.</summary>
/// <remarks>Si el adaptador tiene tope de orden (<see cref="AdapterBinding.Deadline"/>, D-035), acota la orden entera.</remarks>
public sealed class OrderPipeline(
    AdapterRuntime runtime,
    IEnumerable<IPipelineStep> steps,
    IEnumerable<IPipelineBehavior> behaviors)
{
    private readonly IPipelineStep[] _steps = [.. steps];
    private readonly IPipelineBehavior[] _behaviors = [.. behaviors];

    /// <summary>Procesa la solicitud con las piezas de su adaptador; devuelve el desenlace.</summary>
    public async Task<IOrderOutcome> RunAsync(OrderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var binding = runtime.Resolve(request.Adapter);
        if (binding.IsFailure)
        {
            throw new PermanentOrderException($"{binding.Error.Message} Código: {request.Adapter}.");
        }

        var components = binding.Value.Components;
        return binding.Value.Deadline is { } deadline
            ? await deadline.RunAsync(token => RunStepsAsync(request, components, token), cancellationToken).ConfigureAwait(false)
            : await RunStepsAsync(request, components, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IOrderOutcome> RunStepsAsync(OrderRequest request, AdapterComponents components, CancellationToken cancellationToken)
    {
        var state = new PipelineState(request);
        foreach (var step in _steps)
        {
            if (state.Finished)
            {
                break;
            }

            state = await RunStepAsync(new StepContext(step, state, components), cancellationToken).ConfigureAwait(false);
        }

        return state.Outcome ?? throw new InvalidOperationException("La tubería terminó sin desenlace.");
    }

    // Desde Aop 1.1.1 (unimar-shells#G-107) el proxy relanza la excepción original de un paso que falla antes de ceder, sin
    // TargetInvocationException: el clasificador de errores ve el tipo real sin desenvolver nada aquí.
    private static Task<PipelineState> ExecuteStep(StepContext context, CancellationToken cancellationToken) =>
        context.Step.ExecuteAsync(context.State, context.Components, cancellationToken);

    private Task<PipelineState> RunStepAsync(StepContext context, CancellationToken cancellationToken)
    {
        Func<Task<PipelineState>> next = () => ExecuteStep(context, cancellationToken);
        for (var i = _behaviors.Length - 1; i >= 0; i--)
        {
            var behavior = _behaviors[i];
            var inner = next;
            next = () => behavior.HandleAsync(context, inner, cancellationToken);
        }

        return next();
    }
}
