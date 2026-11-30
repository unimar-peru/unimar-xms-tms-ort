using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06;

/// <summary>
/// Las piezas de un <c>LGW-ORT-06</c> apagado (<c>Enabled</c> falso, el valor por omisión): existen para que el registro de
/// adaptadores se arme sin credenciales ni URL, y fallan con el motivo si alguien las usa. Un adaptador apagado no consume.
/// </summary>
internal sealed class DisabledAdapter : IOrderValidator, IOrderHomologator, IProviderPrecheck, IOrderTranslator, IProviderSession, IProviderGateway, IErrorClassifier
{
    private const string Reason = "LGW-ORT-06 está apagado (Xms:Adapters:LGW-ORT-06:Enabled): no procesa órdenes.";

    public static AdapterComponents Components()
    {
        var disabled = new DisabledAdapter();
        return new AdapterComponents(disabled, disabled, disabled, disabled, disabled, disabled, disabled);
    }

    public Result<OrderRequest> Validate(OrderRequest request) => throw new InvalidOperationException(Reason);

    public Task<Result<OrderRequest>> HomologateAsync(OrderRequest request, CancellationToken cancellationToken) => throw new InvalidOperationException(Reason);

    public Task<Result<OrderRequest>> CheckAsync(OrderRequest request, ProviderSession session, CancellationToken cancellationToken) => throw new InvalidOperationException(Reason);

    public Result<ProviderCall> Translate(OrderRequest request) => throw new InvalidOperationException(Reason);

    public Task<ProviderSession> AcquireAsync(CancellationToken cancellationToken) => throw new InvalidOperationException(Reason);

    public Task<IOrderOutcome> SendAsync(ProviderCall call, ProviderSession session, CancellationToken cancellationToken) => throw new InvalidOperationException(Reason);

    public ErrorClass Classify(Exception error) => ErrorClass.Unclassified;
}
