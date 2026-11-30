using Unimar.Shells.Net.Aop.Aspects;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Aop;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Application.Pipeline;

/// <summary>Paso 1: validar. Un fallo rechaza la orden con el motivo, sin consultar ni llamar a nadie (RF-XMS-003).</summary>
public sealed class ValidateStep : IPipelineStep
{
    /// <inheritdoc />
    public string Name => "validate";

    /// <inheritdoc />
    public bool CallsProvider => false;

    /// <inheritdoc />
    [LoggerAspect(Type = typeof(IXmsLogger), Expression = "state.Request.Receipt.OrderId.Value", LogDuration = true, LogException = false, LogArguments = [], Instrument = false)]
    [StageAspect("validate")]
    public Task<PipelineState> ExecuteAsync(PipelineState state, AdapterComponents components, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(components);
        var result = components.Validator.Validate(state.Request);
        return Task.FromResult(result.IsSuccess
            ? state with { Request = result.Value }
            : state with { Outcome = OrderRejected.From(result.Error, RejectionOrigin.XmsValidation) });
    }
}

/// <summary>Paso 2: homologar. Un fallo rechaza la orden con el dato que falta, sin llamar al tercero (RF-XMS-004).</summary>
public sealed class HomologateStep : IPipelineStep
{
    /// <inheritdoc />
    public string Name => "homologate";

    /// <inheritdoc />
    public bool CallsProvider => false;

    /// <inheritdoc />
    [LoggerAspect(Type = typeof(IXmsLogger), Expression = "state.Request.Receipt.OrderId.Value", LogDuration = true, LogException = false, LogArguments = [], Instrument = false)]
    [StageAspect("homologate")]
    public async Task<PipelineState> ExecuteAsync(PipelineState state, AdapterComponents components, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(components);
        var result = await components.Homologator.HomologateAsync(state.Request, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? state with { Request = result.Value }
            : state with { Outcome = OrderRejected.From(result.Error, RejectionOrigin.XmsHomologation) };
    }
}

/// <summary>
/// Paso 3: verificar con el tercero lo que exige llamarlo (por ejemplo, que el cliente exista). Llama al tercero, así que lo
/// protege el circuit breaker y sus errores se clasifican como los de la llamada principal.
/// </summary>
public sealed class PrecheckStep : IPipelineStep
{
    /// <inheritdoc />
    public string Name => "precheck";

    /// <inheritdoc />
    public bool CallsProvider => true;

    /// <inheritdoc />
    [LoggerAspect(Type = typeof(IXmsLogger), Expression = "state.Request.Receipt.OrderId.Value", LogDuration = true, LogException = false, LogArguments = [], Instrument = false)]
    [StageAspect("precheck")]
    public Task<PipelineState> ExecuteAsync(PipelineState state, AdapterComponents components, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(components);
        return ProviderFailures.GuardAsync(state, components, async () =>
        {
            var session = await components.Session.AcquireAsync(cancellationToken).ConfigureAwait(false);
            var result = await components.Prechecker.CheckAsync(state.Request, session, cancellationToken).ConfigureAwait(false);
            return result.IsSuccess
                ? state with { Request = result.Value }
                : state with { Outcome = OrderRejected.From(result.Error, RejectionOrigin.Provider) };
        });
    }
}

/// <summary>Paso 4: traducir al contrato del tercero. Un fallo rechaza la orden.</summary>
public sealed class TranslateStep : IPipelineStep
{
    /// <inheritdoc />
    public string Name => "translate";

    /// <inheritdoc />
    public bool CallsProvider => false;

    /// <inheritdoc />
    [LoggerAspect(Type = typeof(IXmsLogger), Expression = "state.Request.Receipt.OrderId.Value", LogDuration = true, LogException = false, LogArguments = [], Instrument = false)]
    [StageAspect("translate")]
    public Task<PipelineState> ExecuteAsync(PipelineState state, AdapterComponents components, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(components);
        var result = components.Translator.Translate(state.Request);
        return Task.FromResult(result.IsSuccess
            ? state with { Call = result.Value }
            : state with { Outcome = OrderRejected.From(result.Error, RejectionOrigin.XmsValidation) });
    }
}

/// <summary>
/// Paso 5: llamar al tercero con su sesión. Un error se clasifica: de negocio rechaza la orden; de disponibilidad se
/// relanza como <see cref="ProviderUnavailableException"/> (infraestructura); permanente se relanza como
/// <see cref="PermanentOrderException"/> (DLQ); el resto se relanza tal cual (fallo de la orden, reintento en sitio).
/// </summary>
public sealed class CallProviderStep : IPipelineStep
{
    /// <summary>Código del rechazo por una decisión de negocio del tercero.</summary>
    public const string BusinessRejection = ProviderFailures.BusinessRejection;

    /// <inheritdoc />
    public string Name => "call";

    /// <inheritdoc />
    public bool CallsProvider => true;

    /// <inheritdoc />
    [LoggerAspect(Type = typeof(IXmsLogger), Expression = "state.Request.Receipt.OrderId.Value", LogDuration = true, LogException = false, LogArguments = [], Instrument = false)]
    [StageAspect("call")]
    public Task<PipelineState> ExecuteAsync(PipelineState state, AdapterComponents components, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(components);
        var call = state.Call ?? throw new InvalidOperationException("No hay llamada traducida que enviar.");
        return ProviderFailures.GuardAsync(state, components, async () =>
        {
            var session = await components.Session.AcquireAsync(cancellationToken).ConfigureAwait(false);
            var outcome = await components.Gateway.SendAsync(call, session, cancellationToken).ConfigureAwait(false);
            return state with { Outcome = outcome };
        });
    }
}

/// <summary>Qué se hace con un error de una llamada al tercero: lo decide el clasificador del adaptador (ISP, Strategy).</summary>
internal static class ProviderFailures
{
    /// <summary>Código del rechazo por una decisión de negocio del tercero sin motivo propio.</summary>
    public const string BusinessRejection = "provider.rejected";

    /// <summary>Ejecuta <paramref name="action"/> y traduce sus errores según la clasificación del adaptador.</summary>
    public static async Task<PipelineState> GuardAsync(PipelineState state, AdapterComponents components, Func<Task<PipelineState>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception error) when (error is not (OperationCanceledException or ProviderUnavailableException or PermanentOrderException))
        {
            var kind = components.Classifier.Classify(error);
            if (kind == ErrorClass.Unclassified)
            {
                throw;
            }

            return Handle(state, kind, error);
        }
    }

    private static PipelineState Handle(PipelineState state, ErrorClass kind, Exception error) => kind switch
    {
        ErrorClass.Business => state with { Outcome = new OrderRejected(BusinessRejection, "El tercero rechazó la solicitud.", RejectionOrigin.Provider) },
        ErrorClass.Unavailable => throw new ProviderUnavailableException(state.Request.Adapter, error),
        ErrorClass.Permanent => throw new PermanentOrderException($"La orden no se puede procesar en {state.Request.Adapter}.", error),
        _ => throw new System.Diagnostics.UnreachableException(),
    };
}
