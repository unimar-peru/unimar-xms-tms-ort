using FluentAssertions;
using Unimar.Shells.Net.Messaging;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Messaging;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Test.Support;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Application.Test.Messaging;

public sealed class ConsumptionScopeTest
{
    [Fact]
    public void Sin_mensaje_en_consumo_pedir_el_adaptador_es_un_error()
    {
        FluentActions.Invoking(() => new ConsumptionScope().Adapter).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Dentro_del_ambito_se_ve_el_adaptador_y_el_localizador_y_al_salir_se_restaura()
    {
        var scope = new ConsumptionScope();

        using (scope.Enter(Samples.Eco, Samples.Tx))
        {
            scope.Adapter.Should().Be(Samples.Eco);
            scope.Transaction.Should().Be(Samples.Tx);
        }

        scope.Transaction.Should().BeNull();
        FluentActions.Invoking(() => scope.Adapter).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task El_ambito_viaja_con_el_flujo_asincrono()
    {
        var scope = new ConsumptionScope();
        using var frame = scope.Enter(Samples.Eco, null);

        var seen = await Task.Run(async () =>
        {
            await Task.Yield();
            return scope.Adapter;
        });

        seen.Should().Be(Samples.Eco);
    }

    [Fact]
    public void Un_ambito_anidado_restaura_el_exterior()
    {
        var scope = new ConsumptionScope();
        var other = AdapterCode.Parse("LGW-ORT-06");
        using var outer = scope.Enter(Samples.Eco, Samples.Tx);

        using (scope.Enter(other, null))
        {
            scope.Adapter.Should().Be(other);
        }

        scope.Adapter.Should().Be(Samples.Eco);
    }
}

public sealed class SilOrderHandlersTest
{
    private static (SilOrderIssuedHandler Handler, InMemoryCorrelationStore Store, RecordingPublisher Publisher) Build(ConsumptionScope scope)
    {
        var store = new InMemoryCorrelationStore();
        var publisher = new RecordingPublisher();
        var time = new FixedTime(DateTimeOffset.UnixEpoch);
        var runtime = new AdapterRuntime(
            new AdapterRegistry(AdapterCatalog.Registrations),
            [new TestModule(Samples.Eco, Samples.Components())],
            Samples.EmptyServices);
        var processor = OrderProcessors.Create(
            store, new InMemoryShortTransaction(), (publisher, new OrderPipeline(runtime, [new HomologateStep(), new TranslateStep(), new CallProviderStep()], []), time));
        return (new SilOrderIssuedHandler(processor, scope, time), store, publisher);
    }

    private static readonly IntegrationMessageContext Context = new(Guid.NewGuid(), SilOrderSubscriptions.IssuedType, 1, DateTimeOffset.UnixEpoch);

    [Fact]
    public async Task El_manejador_adopta_el_adaptador_y_el_localizador_del_ambito()
    {
        var scope = new ConsumptionScope();
        var (handler, store, publisher) = Build(scope);
        using var frame = scope.Enter(Samples.Eco, Samples.Tx);

        await handler.HandleAsync(new SilOrderIssued("ORD-1", 1), Context, CancellationToken.None);

        store.Rows.Single().TransactionId.Should().Be(Samples.Tx);
        publisher.Staged.Single().AdapterCode.Should().Be("ECO-TST-00");
    }

    [Fact]
    public async Task Sin_localizador_en_las_cabeceras_se_acuna_uno_nuevo_y_valido()
    {
        var scope = new ConsumptionScope();
        var (handler, store, _) = Build(scope);
        using var frame = scope.Enter(Samples.Eco, null);

        await handler.HandleAsync(new SilOrderIssued("ORD-1", 1), Context, CancellationToken.None);

        TransactionId.IsWellFormed(store.Rows.Single().TransactionId.Value).Should().BeTrue();
    }

    [Fact]
    public async Task Un_mensaje_invalido_es_permanente_y_va_a_la_DLQ_sin_reintentos()
    {
        var scope = new ConsumptionScope();
        var (handler, store, _) = Build(scope);
        using var frame = scope.Enter(Samples.Eco, Samples.Tx);

        var run = () => handler.HandleAsync(new SilOrderIssued(string.Empty, 1), Context, CancellationToken.None);

        await run.Should().ThrowAsync<Application.Resilience.PermanentOrderException>();
        store.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task La_anulacion_se_procesa_como_cancelacion()
    {
        var scope = new ConsumptionScope();
        var (_, store, publisher) = Build(scope);
        var time = new FixedTime(DateTimeOffset.UnixEpoch);
        OrderAction? seen = null;
        var gateway = new DelegateGateway();
        var translator = new DelegateTranslator(request =>
        {
            seen = request.Action;
            return Domain.Common.Result<ProviderCall>.Success(new ProviderCall("cancel", "{}"));
        });
        var runtime = new AdapterRuntime(
            new AdapterRegistry(AdapterCatalog.Registrations),
            [new TestModule(Samples.Eco, Samples.Components(new ComponentOverrides { Gateway = gateway, Translator = translator }))],
            Samples.EmptyServices);
        var processor = OrderProcessors.Create(
            store, new InMemoryShortTransaction(), (publisher, new OrderPipeline(runtime, [new HomologateStep(), new TranslateStep(), new CallProviderStep()], []), time));
        using var frame = scope.Enter(Samples.Eco, Samples.Tx);

        await new SilOrderCancelledHandler(processor, scope, time)
            .HandleAsync(new SilOrderCancelled("ORD-1", 1), Context, CancellationToken.None);

        seen.Should().Be(OrderAction.Cancel);
    }
}
