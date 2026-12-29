using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Shells.Net.Aop;
using Unimar.Shells.Net.Aop.Aspects;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Aop;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Application.Test.Support;

internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

internal sealed class InMemoryCorrelationStore : ICorrelationStore
{
    /// <summary>Los envíos registrados en la fase 1 (D-058), en la misma «unidad de trabajo».</summary>
    public InMemoryDispatchStore Dispatches { get; } = new();

    private readonly List<OrderCorrelation> _rows = [];

    public int Saves { get; private set; }

    public IReadOnlyList<OrderCorrelation> Rows => _rows;

    public Task<OrderCorrelation?> FindAsync(AdapterCode adapter, OrderId orderId, CancellationToken cancellationToken) =>
        Task.FromResult(_rows.SingleOrDefault(row => row.Adapter == adapter && row.OrderId == orderId));

    public void Add(OrderCorrelation correlation) => _rows.Add(correlation);

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        Saves++;
        return Task.CompletedTask;
    }
}

/// <summary>
/// Transacción corta en memoria: cuenta las transacciones y cuántas están abiertas en cada instante (para probar que la llamada al
/// tercero corre con ninguna), y lleva el inbox como un conjunto de (grupo, mensaje).
/// </summary>
internal sealed class InMemoryShortTransaction : IShortTransaction
{
    public int Runs { get; private set; }

    public int Open { get; private set; }

    public HashSet<(string Group, Guid MessageId)> Inbox { get; } = [];

    public async Task RunAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        Open++;
        try
        {
            await work(cancellationToken);
        }
        finally
        {
            Open--;
            Runs++;
        }
    }

    public async Task<bool> RunOnceAsync(OrderRequest request, Func<CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        var first = false;
        await RunAsync(async ct =>
        {
            first = Inbox.Add((AdapterNaming.ConsumerGroup(request.Adapter), request.MessageId));
            if (first)
            {
                await work(ct);
            }
        }, cancellationToken);
        return first;
    }
}

internal static class OrderProcessors
{
    public static OrderProcessor Create(
        InMemoryCorrelationStore store,
        InMemoryShortTransaction transaction,
        (IResultPublisher Publisher, OrderPipeline Pipeline, TimeProvider Time) parts) =>
        Create(store, transaction, (parts.Publisher, parts.Pipeline, parts.Time, null));

    /// <summary>Igual, con las líneas de negocio de la recepción y del cierre en <c>Log</c>.</summary>
    public static OrderProcessor Create(
        InMemoryCorrelationStore store,
        InMemoryShortTransaction transaction,
        (IResultPublisher Publisher, OrderPipeline Pipeline, TimeProvider Time, MovementLogger? Log) parts)
    {
        var log = parts.Log;
        var reservation = new OrderReservation(new ReservationStores(store, store.Dispatches), parts.Time, NullLogger<OrderReservation>.Instance);
        return new(
            new OrderIntake(transaction, reservation, log?.For<OrderIntake>() ?? NullLogger<OrderIntake>.Instance),
            parts.Pipeline,
            new OrderCompletion(transaction, new OutcomeRecorder(store, parts.Publisher, parts.Time), log?.For<OrderCompletion>() ?? NullLogger<OrderCompletion>.Instance));
    }
}

/// <summary>Lector de órdenes huérfanas que nunca encuentra ninguna: completa el puerto que pone Infrastructure.</summary>
internal sealed class NoStaleOrders : IStaleOrderReader
{
    public Task<StaleOrderPage> FindAsync(StaleOrderQuery query, CancellationToken cancellationToken) => Task.FromResult(StaleOrderPage.Empty);
}

internal sealed class RecordingPublisher : IResultPublisher
{
    public List<TmsOrderAcknowledgement> Staged { get; } = [];

    public List<AcknowledgementTrace> Traces { get; } = [];

    public void Stage(TmsOrderAcknowledgement acknowledgement, AcknowledgementTrace trace)
    {
        Staged.Add(acknowledgement);
        Traces.Add(trace);
    }
}

/// <summary>Un freno que cuenta las llamadas y las deja pasar (o falla como un circuito abierto).</summary>
internal sealed class CountingBreaker : IKeyedCircuitBreaker
{
    public int Calls { get; private set; }

    public bool Open { get; set; }

    public List<string> Keys { get; } = [];

    public ValueTask<T> ExecuteAsync<T>(string key, Func<CancellationToken, ValueTask<T>> action, CancellationToken cancellationToken = default)
    {
        Calls++;
        Keys.Add(key);
        return Open ? ValueTask.FromException<T>(new CircuitOpenException(key)) : action(cancellationToken);
    }
}

internal sealed class DelegateHomologator(Func<OrderRequest, Result<OrderRequest>>? rule = null) : IOrderHomologator
{
    public Task<Result<OrderRequest>> HomologateAsync(OrderRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(rule?.Invoke(request) ?? Result<OrderRequest>.Success(request));
}

internal sealed class DelegateValidator(Func<OrderRequest, Result<OrderRequest>>? rule = null) : IOrderValidator
{
    public Result<OrderRequest> Validate(OrderRequest request) => rule?.Invoke(request) ?? Result<OrderRequest>.Success(request);
}

internal sealed class DelegatePrecheck(Func<OrderRequest, Result<OrderRequest>>? rule = null) : IProviderPrecheck
{
    public int Checks { get; private set; }

    public Task<Result<OrderRequest>> CheckAsync(OrderRequest request, ProviderSession session, CancellationToken cancellationToken)
    {
        Checks++;
        return Task.FromResult(rule?.Invoke(request) ?? Result<OrderRequest>.Success(request));
    }
}

internal sealed class DelegateTranslator(Func<OrderRequest, Result<ProviderCall>>? rule = null) : IOrderTranslator
{
    public Result<ProviderCall> Translate(OrderRequest request) =>
        rule?.Invoke(request) ?? Result<ProviderCall>.Success(new ProviderCall("op", "{}"));
}

internal sealed class DelegateGateway(Func<ProviderCall, Task<IOrderOutcome>>? send = null) : IProviderGateway
{
    public int Sent { get; private set; }

    public Task<IOrderOutcome> SendAsync(ProviderCall call, ProviderSession session, CancellationToken cancellationToken)
    {
        Sent++;
        return send is null ? Task.FromResult<IOrderOutcome>(new OrderAccepted("ORT-1")) : send(call);
    }
}

internal sealed class NoSession : IProviderSession
{
    public Task<ProviderSession> AcquireAsync(CancellationToken cancellationToken) => Task.FromResult(ProviderSession.None);
}

internal sealed class DelegateClassifier(Func<Exception, ErrorClass>? rule = null) : IErrorClassifier
{
    public ErrorClass Classify(Exception error) => rule?.Invoke(error) ?? ErrorClass.Unclassified;
}

internal sealed class TestModule(AdapterCode code, AdapterComponents components) : IAdapterModule
{
    public AdapterCode Code => code;

    public AdapterComponents Create(IServiceProvider services) => components;
}

internal sealed record ComponentOverrides
{
    public IProviderGateway? Gateway { get; init; }

    public IOrderValidator? Validator { get; init; }

    public IOrderHomologator? Homologator { get; init; }

    public IProviderPrecheck? Prechecker { get; init; }

    public IOrderTranslator? Translator { get; init; }

    public IErrorClassifier? Classifier { get; init; }
}

internal static class Samples
{
    public static readonly AdapterCode Eco = AdapterCode.Parse("ECO-TST-00");
    public static readonly TransactionId Tx = TransactionId.Create("TX-2026-ABCDEFGH").Value;

    public static IServiceProvider EmptyServices { get; } = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(new Microsoft.Extensions.DependencyInjection.ServiceCollection());

    public static AdapterComponents Components(ComponentOverrides? overrides = null) =>
        new(
            overrides?.Validator ?? new DelegateValidator(),
            overrides?.Homologator ?? new DelegateHomologator(),
            overrides?.Prechecker ?? new DelegatePrecheck(),
            overrides?.Translator ?? new DelegateTranslator(),
            new NoSession(),
            overrides?.Gateway ?? new DelegateGateway(),
            overrides?.Classifier ?? new DelegateClassifier());

    public static OrderRequest Request(long version = 1, string? erp = "ERP-1", AdapterCode? adapter = null) =>
        new(
            new OrderReceipt(adapter ?? Eco, OrderId.Create("ORD-1").Value, OrderVersion.Create(version).Value, Tx, erp is null ? null : ErpCodigo.Create(erp).Value),
            OrderAction.Upsert,
            JsonDocument.Parse("{}").RootElement)
        {
            MessageId = Guid.NewGuid(),
            Dispatch = new DispatchReference(DispatchId, "ECO_TEST", Guid.Parse("0193b500-7c2e-7a10-8b3c-4d5e6f708501"), erp),
        };

    /// <summary>El <c>ce_id</c> del envío de las solicitudes de ejemplo.</summary>
    public static readonly Guid DispatchId = Guid.Parse("0193b5a0-1c2d-7e3f-8a4b-5c6d7e8f9a01");
}

/// <summary>
/// Pasos de la tubería tal como los resuelve producción (D-044): cada uno envuelto en el proxy de Aop, de modo que
/// <c>[StageAspect]</c> marque la etapa en la excepción. Con <c>new ValidateStep()</c> no hay aspectos y no hay marca.
/// </summary>
internal static class ProxiedSteps
{
    public static IPipelineStep[] Create()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddXmsAop();
        services.AddKeyedSingleton<Unimar.Shells.Net.Aop.Aspects.ILogger>(typeof(IXmsLogger), new SilentAopLogger());
        return [.. services.BuildServiceProvider().GetServices<IPipelineStep>()];
    }

    private sealed class SilentAopLogger : Unimar.Shells.Net.Aop.Aspects.ILogger
    {
        public void OnEntry(IJoinPoint joinPoint, Argument[] arguments, string requestId) { }
        public void OnExit(IJoinPoint joinPoint, Return @return, string requestId, long duration) { }
        public void OnExit(IJoinPoint joinPoint, string requestId, long duration) { }
        public void OnExit(IJoinPoint joinPoint, Return @return, string requestId) { }
        public void OnExit(IJoinPoint joinPoint, string requestId) { }
        public void OnException(IJoinPoint joinPoint, string requestId, Exception ex) { }
    }
}

internal sealed class InMemoryDispatchStore : IDispatchStore
{
    public List<DispatchRecord> Rows { get; } = [];

    public Task<DispatchRecord?> FindAsync(Guid dispatchId, CancellationToken cancellationToken) =>
        Task.FromResult(Rows.SingleOrDefault(d => d.DispatchId == dispatchId));

    public void Add(DispatchRecord dispatch) => Rows.Add(dispatch);
}

internal sealed class InMemoryCancellationStore : ICancellationStore
{
    public List<CancellationRecord> Rows { get; } = [];

    public Task<CancellationRecord?> FindAsync(string idempotencyKey, CancellationToken cancellationToken) =>
        Task.FromResult(Rows.SingleOrDefault(c => c.IdempotencyKey == idempotencyKey));

    public void Add(CancellationRecord cancellation) => Rows.Add(cancellation);
}
