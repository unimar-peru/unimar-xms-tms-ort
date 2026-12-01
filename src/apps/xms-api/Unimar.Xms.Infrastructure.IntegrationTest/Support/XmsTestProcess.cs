using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Infrastructure.IntegrationTest.Support;

/// <summary>El «tercero»: guarda una orden por <c>erpCodigo</c> (upsert) y deja pasar un gancho en cada llamada.</summary>
internal sealed class FakeThirdParty : IProviderGateway
{
    private readonly ConcurrentDictionary<string, int> _submissions = new(StringComparer.Ordinal);

    public Func<ProviderCall, Task>? OnCall { get; set; }

    public int Calls => _submissions.Values.Sum();

    public int Orders => _submissions.Count;

    public async Task<IOrderOutcome> SendAsync(ProviderCall call, ProviderSession session, CancellationToken cancellationToken)
    {
        var erp = JsonDocument.Parse(call.Body).RootElement.GetProperty("erp").GetString()!;
        _submissions.AddOrUpdate(erp, 1, (_, n) => n + 1);
        if (OnCall is not null)
        {
            await OnCall(call);
        }

        return new OrderAccepted("ORT-" + erp);
    }
}

/// <summary>Un «proceso» de XMS: el grafo real de servicios sobre una base, con un tercero de prueba en lugar de un adaptador real.</summary>
internal static class XmsTestProcess
{
    public static readonly AdapterCode Eco = AdapterCode.Parse("ECO-TST-00");

    public static readonly TransactionId Tx = TransactionId.Create("TX-2026-ABCDEFGH").Value;

    public static ServiceProvider Build(string connectionString, FakeThirdParty thirdParty)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Xms"] = connectionString,
            ["Xms:Adapters:ECO-TST-00:Enabled"] = "true",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(configuration.GetSection(XmsOptions.SectionName).Get<XmsOptions>() ?? new XmsOptions());
        services.AddXmsApplication();
        services.AddSingleton<IAdapterModule>(new ThirdPartyModule(thirdParty));
        services.AddXmsInfrastructure(configuration);
        return services.BuildServiceProvider();
    }

    public static OrderRequest Request(string order, string erp, long version)
    {
        var id = Guid.NewGuid();
        return new OrderRequest(
            new OrderReceipt(Eco, OrderId.Create(order).Value, OrderVersion.Create(version).Value, Tx, ErpCodigo.Create(erp).Value),
            OrderAction.Upsert,
            JsonDocument.Parse("{}").RootElement)
        {
            MessageId = id,
            // El acuse va con clave = dispatchId (D-057); para contar los de una orden, la traza del acuse lleva la orden.
            Dispatch = new DispatchReference(id, "ECO_TEST", Guid.Parse("0193b500-7c2e-7a10-8b3c-4d5e6f708501"), order),
        };
    }

    private sealed class ThirdPartyModule(FakeThirdParty gateway) : IAdapterModule
    {
        public AdapterCode Code => Eco;

        public AdapterComponents Create(IServiceProvider services) => new(
            new PassValidator(), new PassHomologator(), new PassPrecheck(), new ErpTranslator(), new NoSession(), gateway, new NoClassifier());
    }

    private sealed class PassValidator : IOrderValidator
    {
        public Result<OrderRequest> Validate(OrderRequest request) => Result<OrderRequest>.Success(request);
    }

    private sealed class PassHomologator : IOrderHomologator
    {
        public Task<Result<OrderRequest>> HomologateAsync(OrderRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(Result<OrderRequest>.Success(request));
    }

    private sealed class PassPrecheck : IProviderPrecheck
    {
        public Task<Result<OrderRequest>> CheckAsync(OrderRequest request, ProviderSession session, CancellationToken cancellationToken) =>
            Task.FromResult(Result<OrderRequest>.Success(request));
    }

    private sealed class ErpTranslator : IOrderTranslator
    {
        public Result<ProviderCall> Translate(OrderRequest request) =>
            Result<ProviderCall>.Success(new ProviderCall("upsert", JsonSerializer.Serialize(new { erp = request.Receipt.ErpCodigo!.Value })));
    }

    private sealed class NoSession : IProviderSession
    {
        public Task<ProviderSession> AcquireAsync(CancellationToken cancellationToken) => Task.FromResult(ProviderSession.None);
    }

    private sealed class NoClassifier : IErrorClassifier
    {
        public ErrorClass Classify(Exception error) => ErrorClass.Unclassified;
    }
}
