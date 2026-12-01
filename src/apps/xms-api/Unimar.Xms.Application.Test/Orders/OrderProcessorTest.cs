using FluentAssertions;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Application.Test.Support;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Correlation;

namespace Unimar.Xms.Application.Test.Orders;

public sealed class OrderProcessorTest
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Lo que sobrevive a una caída del proceso: la base, el inbox y el outbox.</summary>
    private sealed record Shared(InMemoryCorrelationStore Store, InMemoryShortTransaction Transaction, RecordingPublisher Publisher);

    private sealed class Harness
    {
        public InMemoryCorrelationStore Store { get; }

        public InMemoryShortTransaction Transaction { get; }

        public RecordingPublisher Publisher { get; }

        public OrderProcessor Processor { get; }

        public Shared State => new(Store, Transaction, Publisher);

        public Harness(DelegateGateway? gateway = null, IOrderHomologator? homologator = null, Shared? state = null)
        {
            Store = state?.Store ?? new InMemoryCorrelationStore();
            Transaction = state?.Transaction ?? new InMemoryShortTransaction();
            Publisher = state?.Publisher ?? new RecordingPublisher();
            var time = new FixedTime(Now);
            var runtime = new AdapterRuntime(
                new AdapterRegistry(AdapterCatalog.Registrations),
                [new TestModule(Samples.Eco, Samples.Components(new ComponentOverrides { Gateway = gateway, Homologator = homologator }))],
                Samples.EmptyServices);
            var pipeline = new OrderPipeline(runtime, [new HomologateStep(), new TranslateStep(), new CallProviderStep()], []);
            Processor = OrderProcessors.Create(Store, Transaction, (Publisher, pipeline, time));
        }
    }

    [Fact]
    public async Task Una_orden_nueva_abre_la_correlacion_la_acepta_y_deja_el_acuse_en_el_outbox()
    {
        var harness = new Harness();

        await harness.Processor.ProcessAsync(Samples.Request(), CancellationToken.None);

        var row = harness.Store.Rows.Should().ContainSingle().Subject;
        row.Status.Should().Be(CorrelationStatus.Accepted);
        row.OrtNumber.Should().Be("ORT-1");
        row.TransactionId.Should().Be(Samples.Tx);
        harness.Store.Saves.Should().Be(2, "una al reservar y otra al registrar el resultado");
        harness.Transaction.Runs.Should().Be(2, "dos transacciones cortas: reservar y cerrar");
        harness.Publisher.Staged.Should().ContainSingle().Which.Should().BeOfType<TmsOrderAccepted>();
    }

    [Fact]
    public async Task Una_version_posterior_actualiza_la_misma_fila()
    {
        var harness = new Harness();
        await harness.Processor.ProcessAsync(Samples.Request(version: 1), CancellationToken.None);

        await harness.Processor.ProcessAsync(Samples.Request(version: 2), CancellationToken.None);

        harness.Store.Rows.Should().ContainSingle().Which.LastVersion.Value.Should().Be(2);
        harness.Publisher.Staged.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(1)]
    public async Task Una_version_igual_o_menor_se_descarta_sin_llamar_ni_publicar_ni_guardar(long version)
    {
        var gateway = new DelegateGateway();
        var harness = new Harness(gateway);
        await harness.Processor.ProcessAsync(Samples.Request(version: 2), CancellationToken.None);
        var sent = gateway.Sent;
        var saves = harness.Store.Saves;
        var runs = harness.Transaction.Runs;

        await harness.Processor.ProcessAsync(Samples.Request(version: version), CancellationToken.None);

        gateway.Sent.Should().Be(sent);
        harness.Store.Saves.Should().Be(saves);
        harness.Transaction.Runs.Should().Be(runs + 1, "solo la transacción corta de la guardia");
        harness.Publisher.Staged.Should().ContainSingle();
        harness.Store.Rows.Single().LastVersion.Value.Should().Be(2);
    }

    [Fact]
    public async Task Un_rechazo_de_validacion_se_correlaciona_y_se_publica_como_rechazo_sin_reintento()
    {
        var homologator = new DelegateHomologator(_ => Result<OrderRequest>.Failure(new Error("catalog.missing", "Sin equivalencia.")));
        var harness = new Harness(homologator: homologator);

        await harness.Processor.ProcessAsync(Samples.Request(), CancellationToken.None);

        harness.Store.Rows.Single().Status.Should().Be(CorrelationStatus.Rejected);
        harness.Store.Rows.Single().RejectionCode.Should().Be("catalog.missing");
        harness.Publisher.Staged.Single().Should().BeOfType<TmsOrderRejected>().Which.ReasonCode.Should().Be("catalog.missing");
    }

    [Fact]
    public async Task Un_fallo_de_infraestructura_no_publica_deja_la_orden_en_curso_y_se_propaga_para_reintentar()
    {
        var gateway = new DelegateGateway(_ => Task.FromException<IOrderOutcome>(new ProviderUnavailableException(Samples.Eco)));
        var harness = new Harness(gateway);

        var run = () => harness.Processor.ProcessAsync(Samples.Request(), CancellationToken.None);

        await run.Should().ThrowAsync<ProviderUnavailableException>();
        harness.Publisher.Staged.Should().BeEmpty();
        harness.Store.Rows.Should().ContainSingle().Which.Status.Should().Be(CorrelationStatus.Received, "queda reservada «en curso», sin resultado");
        harness.Transaction.Inbox.Should().BeEmpty("el inbox se marca con el resultado: la reentrega se procesa");
    }

    [Fact]
    public async Task Las_dependencias_nulas_son_errores_de_programacion()
    {
        var harness = new Harness();

        await FluentActions.Awaiting(() => harness.Processor.ProcessAsync(null!, CancellationToken.None)).Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public async Task Una_aceptacion_sin_numero_de_ORT_se_correlaciona_y_se_publica_igual_con_el_numero_vacio()
    {
        var gateway = new DelegateGateway(_ => Task.FromResult<IOrderOutcome>(new OrderAccepted(null)));
        var harness = new Harness(gateway);

        await harness.Processor.ProcessAsync(Samples.Request(), CancellationToken.None);

        var row = harness.Store.Rows.Should().ContainSingle().Subject;
        row.Status.Should().Be(CorrelationStatus.Accepted);
        row.OrtNumber.Should().BeNull();
        harness.Publisher.Staged.Should().ContainSingle().Which.Should().BeOfType<TmsOrderAccepted>().Which.ExternalReference.Should().BeNull();
    }

    [Fact]
    public async Task La_llamada_al_tercero_corre_sin_ninguna_transaccion_abierta_y_con_la_orden_ya_reservada_en_curso()
    {
        var store = new InMemoryCorrelationStore();
        var transaction = new InMemoryShortTransaction();
        var open = new List<int>();
        var status = new List<CorrelationStatus>();
        var gateway = new DelegateGateway(_ =>
        {
            open.Add(transaction.Open);
            status.Add(store.Rows.Single().Status);
            return Task.FromResult<IOrderOutcome>(new OrderAccepted("ORT-1"));
        });
        var harness = new Harness(gateway, state: new Shared(store, transaction, new RecordingPublisher()));

        await harness.Processor.ProcessAsync(Samples.Request(), CancellationToken.None);

        open.Should().Equal([0], "D-027: la llamada no retiene transacción ni conexión");
        status.Should().Equal([CorrelationStatus.Received], "la reserva ya estaba confirmada antes de llamar");
        harness.Transaction.Runs.Should().Be(2);
    }

    [Fact]
    public async Task Si_el_proceso_cae_tras_llamar_y_antes_de_registrar_la_reentrega_retoma_la_orden_en_curso_sin_duplicar_el_resultado()
    {
        var message = Guid.NewGuid();
        var crashing = new Harness(new DelegateGateway(_ => throw new OperationCanceledException("el proceso cae tras la llamada")));
        await FluentActions.Awaiting(() => crashing.Processor.ProcessAsync((Samples.Request() with { MessageId = message }), CancellationToken.None))
            .Should().ThrowAsync<OperationCanceledException>();
        crashing.Store.Rows.Single().Status.Should().Be(CorrelationStatus.Received, "huérfana: reservada y sin resultado");
        crashing.Publisher.Staged.Should().BeEmpty();
        var gateway = new DelegateGateway();
        var restarted = new Harness(gateway, state: crashing.State);

        await restarted.Processor.ProcessAsync((Samples.Request() with { MessageId = message }), CancellationToken.None);

        gateway.Sent.Should().Be(1, "se repite la llamada, idempotente por erpCodigo en el tercero");
        restarted.Store.Rows.Single().Status.Should().Be(CorrelationStatus.Accepted);
        restarted.Publisher.Staged.Should().ContainSingle("un solo resultado publicado").Which.Should().BeOfType<TmsOrderAccepted>();
        restarted.Transaction.Inbox.Should().ContainSingle();
    }

    [Fact]
    public async Task Si_el_proceso_cae_tras_llamar_y_la_reentrega_vuelve_a_caer_la_orden_sigue_en_curso_y_el_inbox_sin_marcar()
    {
        var message = Guid.NewGuid();
        var first = new Harness(new DelegateGateway(_ => throw new OperationCanceledException("cae")));
        await FluentActions.Awaiting(() => first.Processor.ProcessAsync((Samples.Request() with { MessageId = message }), CancellationToken.None)).Should().ThrowAsync<OperationCanceledException>();
        var second = new Harness(new DelegateGateway(_ => throw new OperationCanceledException("cae otra vez")), state: first.State);
        await FluentActions.Awaiting(() => second.Processor.ProcessAsync((Samples.Request() with { MessageId = message }), CancellationToken.None)).Should().ThrowAsync<OperationCanceledException>();

        second.Store.Rows.Single().Status.Should().Be(CorrelationStatus.Received);
        second.Transaction.Inbox.Should().BeEmpty();
        second.Publisher.Staged.Should().BeEmpty();
    }

    [Fact]
    public async Task Una_orden_huerfana_se_retoma_aunque_llegue_como_otro_mensaje_de_la_misma_version_y_publica_una_sola_vez()
    {
        var crashing = new Harness(new DelegateGateway(_ => throw new OperationCanceledException("cae")));
        await FluentActions.Awaiting(() => crashing.Processor.ProcessAsync(Samples.Request(), CancellationToken.None)).Should().ThrowAsync<OperationCanceledException>();
        var restarted = new Harness(state: crashing.State);

        await restarted.Processor.ProcessAsync(Samples.Request(), CancellationToken.None);
        await restarted.Processor.ProcessAsync(Samples.Request(), CancellationToken.None);

        restarted.Publisher.Staged.Should().ContainSingle("la tercera entrega ve la versión ya resuelta y se descarta");
        restarted.Store.Rows.Single().Status.Should().Be(CorrelationStatus.Accepted);
    }

    [Fact]
    public async Task La_reentrega_del_mismo_mensaje_ya_resuelto_no_llama_ni_publica_otra_vez()
    {
        var message = Guid.NewGuid();
        var gateway = new DelegateGateway();
        var harness = new Harness(gateway);
        await harness.Processor.ProcessAsync((Samples.Request() with { MessageId = message }), CancellationToken.None);

        await harness.Processor.ProcessAsync((Samples.Request() with { MessageId = message }), CancellationToken.None);

        gateway.Sent.Should().Be(1);
        harness.Publisher.Staged.Should().ContainSingle();
        harness.Transaction.Inbox.Should().ContainSingle();
    }

    [Fact]
    public async Task Si_una_version_posterior_reemplaza_a_la_que_estaba_en_la_llamada_el_resultado_viejo_no_se_registra_ni_se_publica()
    {
        var store = new InMemoryCorrelationStore();
        var transaction = new InMemoryShortTransaction();
        var publisher = new RecordingPublisher();
        Harness? newer = null;
        var gateway = new DelegateGateway(_ =>
        {
            // Mientras v1 espera a LOGAWARE, llega y se resuelve v2 (otro proceso tras un rebalance).
            newer!.Processor.ProcessAsync(Samples.Request(version: 2), CancellationToken.None).GetAwaiter().GetResult();
            return Task.FromResult<IOrderOutcome>(new OrderAccepted("ORT-OLD"));
        });
        var older = new Harness(gateway, state: new Shared(store, transaction, publisher));
        newer = new Harness(new DelegateGateway(_ => Task.FromResult<IOrderOutcome>(new OrderAccepted("ORT-NEW"))), state: new Shared(store, transaction, publisher));

        await older.Processor.ProcessAsync(Samples.Request(version: 1), CancellationToken.None);

        var row = store.Rows.Single();
        row.LastVersion.Value.Should().Be(2);
        row.OrtNumber.Should().Be("ORT-NEW");
        publisher.Staged.Should().ContainSingle().Which.ExternalReference.Should().Be("ORT-NEW", "solo sale el acuse de la versión 2");
    }

    [Fact]
    public async Task Un_rechazo_de_validacion_tambien_reserva_y_cierra_en_dos_transacciones_cortas()
    {
        var homologator = new DelegateHomologator(_ => Result<OrderRequest>.Failure(new Error("catalog.missing", "Sin equivalencia.")));
        var harness = new Harness(homologator: homologator);

        await harness.Processor.ProcessAsync(Samples.Request(), CancellationToken.None);

        harness.Transaction.Runs.Should().Be(2);
        harness.Transaction.Open.Should().Be(0);
    }

    [Fact]
    public async Task Cada_fase_con_transaccion_mide_su_duracion_y_la_llamada_al_tercero_no_cuenta_ninguna_transaccion_abierta()
    {
        var phases = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Name == "xms.order.phase.duration")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<double>(OnMeasurement);
#pragma warning disable S107 // La forma de MeasurementCallback<T> la impone la BCL: 4 parámetros.
        void OnMeasurement(System.Diagnostics.Metrics.Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state) =>
            phases.Add((string)tags.ToArray().Single(t => t.Key == "xms.phase").Value!);
#pragma warning restore S107
        listener.Start();
        var inCall = -1;
        InMemoryShortTransaction? transaction = null;
        var gateway = new DelegateGateway(_ =>
        {
            inCall = transaction!.Open;
            return Task.FromResult<IOrderOutcome>(new OrderAccepted("ORT-1"));
        });
        var harness = new Harness(gateway);
        transaction = harness.Transaction;

        await harness.Processor.ProcessAsync(Samples.Request(), CancellationToken.None);

        inCall.Should().Be(0, "durante la llamada al tercero no hay ninguna transacción abierta");
        phases.Should().Contain(["reserve", "close"]);
    }
}
