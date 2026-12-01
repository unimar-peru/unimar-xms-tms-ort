using Microsoft.Extensions.Logging.Abstractions;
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

public sealed class ServiceOrderSentHandlerTest
{
    private static (ServiceOrderSentHandler Handler, InMemoryCorrelationStore Store, RecordingPublisher Publisher) Build(ConsumptionScope scope)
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
        return (new ServiceOrderSentHandler(processor, scope, new DispatchRouting(time, NullLogger<DispatchRouting>.Instance)), store, publisher);
    }

    private static readonly IntegrationMessageContext Context = new(Guid.NewGuid(), ServiceOrderSentContract.EventType, 1, DateTimeOffset.UnixEpoch);

    [Fact]
    public async Task El_manejador_adopta_el_adaptador_y_el_localizador_del_ambito()
    {
        var scope = new ConsumptionScope();
        var (handler, store, publisher) = Build(scope);
        using var frame = scope.Enter(Samples.Eco, Samples.Tx);

        await handler.HandleAsync(SentMessages.Sent(), Context, CancellationToken.None);

        store.Rows.Single().TransactionId.Should().Be(Samples.Tx);
        publisher.Traces.Single().Adapter.ToString().Should().Be("ECO-TST-00");
        publisher.Staged.Single().TargetSystem.Code.Should().Be("ECO_TEST");
    }

    [Fact]
    public async Task Sin_localizador_en_las_cabeceras_se_acuna_uno_nuevo_y_valido()
    {
        var scope = new ConsumptionScope();
        var (handler, store, _) = Build(scope);
        using var frame = scope.Enter(Samples.Eco, null);

        await handler.HandleAsync(SentMessages.Sent(), Context, CancellationToken.None);

        TransactionId.IsWellFormed(store.Rows.Single().TransactionId.Value).Should().BeTrue();
    }

    [Fact]
    public async Task Un_mensaje_invalido_es_permanente_y_va_a_la_DLQ_sin_reintentos()
    {
        var scope = new ConsumptionScope();
        var (handler, store, _) = Build(scope);
        using var frame = scope.Enter(Samples.Eco, Samples.Tx);

        var run = () => handler.HandleAsync(SentMessages.Sent(new() { OrderId = string.Empty }), Context, CancellationToken.None);

        await run.Should().ThrowAsync<Application.Resilience.PermanentOrderException>();
        store.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task Un_envio_a_otro_sistema_destino_o_sin_envio_se_ignora_sin_efecto()
    {
        var scope = new ConsumptionScope();
        var (handler, store, publisher) = Build(scope);
        using var frame = scope.Enter(Samples.Eco, Samples.Tx);

        await handler.HandleAsync(SentMessages.Sent(new() { Target = "OTRO_TMS" }), Context, CancellationToken.None);
        await handler.HandleAsync(SentMessages.Sent(new() { Target = null }), Context, CancellationToken.None);

        store.Rows.Should().BeEmpty();
        publisher.Staged.Should().BeEmpty();
    }

    [Fact]
    public void Cada_adaptador_declara_su_sistema_destino()
    {
        AdapterCatalog.TargetSystemOf(AdapterCatalog.LogawareOrt06).Should().Be("LOGAWARE_TMS");
        AdapterCatalog.TargetSystemOf(AdapterCatalog.EchoTest).Should().Be("ECO_TEST");
        AdapterCatalog.TargetSystemOf(Domain.Adapters.AdapterCode.Parse("ZZZ-AAA-99")).Should().BeNull();
    }
}
