using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Application.Test.Support;
using Unimar.Xms.Domain.Correlation;

namespace Unimar.Xms.Application.Test.Orders;

/// <summary>D-058 y ADR-0304 D8: la anulación síncrona, idempotente por clave, solo sobre el envío aceptado.</summary>
public sealed class OrderCancellationTest
{
    private sealed class World
    {
        public World(Func<ProviderCall, Task<IOrderOutcome>> tms)
        {
            Gateway = new DelegateGateway(call =>
            {
                Calls.Add(call);
                return tms(call);
            });
            var translator = new DelegateTranslator(request =>
            {
                Actions.Add(request.Action);
                Photos.Add(request.Data!.Value.GetRawText());
                Emails.Add(request.SenderEmail);
                return Domain.Common.Result<ProviderCall>.Success(new ProviderCall(request.Action.ToString(), "{}"));
            });
            var runtime = new AdapterRuntime(
                new AdapterRegistry(AdapterCatalog.Registrations),
                [new TestModule(Samples.Eco, Samples.Components(new ComponentOverrides { Gateway = Gateway, Translator = translator }))],
                Samples.EmptyServices);
            var pipeline = new OrderPipeline(runtime, [new TranslateStep(), new CallProviderStep()], []);
            var time = new FixedTime(DateTimeOffset.UnixEpoch);
            Processor = OrderProcessors.Create(Store, new InMemoryShortTransaction(), (Publisher, pipeline, time));
            var stores = new CancellationStores(Store.Dispatches, Cancellations, Store);
            Cancellation = new OrderCancellation(
                pipeline, new CancellationRecording(new InMemoryShortTransaction(), stores, new AcknowledgementOutbox(Publisher, Store, time)), Log.For<OrderCancellation>());
        }

        public InMemoryCorrelationStore Store { get; } = new();

        public MovementLogger Log { get; } = new();

        public InMemoryCancellationStore Cancellations { get; } = new();

        public RecordingPublisher Publisher { get; } = new();

        public DelegateGateway Gateway { get; }

        public List<ProviderCall> Calls { get; } = [];

        public List<OrderAction> Actions { get; } = [];

        public List<string> Photos { get; } = [];

        public List<string?> Emails { get; } = [];

        public OrderProcessor Processor { get; }

        public OrderCancellation Cancellation { get; }

        public static CancellationCommand Command => new(Samples.DispatchId.ToString("D"), Samples.DispatchId) { Caller = "sil-api" };

        /// <summary>La orden de ejemplo recibida y aceptada por el tercero con la ORT «ORT-1».</summary>
        public async Task AcceptedOrderAsync()
        {
            var request = Samples.Request() with { Data = JsonDocument.Parse("""{"sentOrder":{"code":"ERP-1"},"marca":"foto"}""").RootElement };
            await Processor.ProcessAsync(request, CancellationToken.None);
            Publisher.Staged.Clear();
            Calls.Clear();
            Actions.Clear();
            Photos.Clear();
            Emails.Clear();
        }
    }

    private static Task<IOrderOutcome> Accept(ProviderCall call) =>
        Task.FromResult<IOrderOutcome>(new OrderAccepted(call.Operation == nameof(OrderAction.Upsert) ? "ORT-1" : null));

    [Fact]
    public async Task La_fase_1_registra_el_envio_con_su_foto_una_sola_vez()
    {
        var world = new World(Accept);

        await world.AcceptedOrderAsync();
        await world.Processor.ProcessAsync(Samples.Request(), CancellationToken.None);

        var dispatch = world.Store.Dispatches.Rows.Should().ContainSingle().Subject;
        dispatch.DispatchId.Should().Be(Samples.DispatchId);
        dispatch.TargetSystemCode.Should().Be("ECO_TEST");
        dispatch.Photo.Should().Contain("\"marca\":\"foto\"");
    }

    [Fact]
    public async Task Un_envio_aceptado_se_anula_con_la_foto_guarda_el_resultado_y_deja_el_acuse_cancelled()
    {
        var world = new World(Accept);
        await world.AcceptedOrderAsync();

        var result = await world.Cancellation.CancelAsync(World.Command, CancellationToken.None);

        result.Should().Be(new CancellationResult.Accepted("ORT-1"), "el tercero no repite la ORT y vale la que XMS conocía");
        world.Actions.Should().Equal(OrderAction.Cancel);
        world.Photos.Single().Should().Contain("\"marca\":\"foto\"");
        world.Cancellations.Rows.Should().ContainSingle().Which.Accepted.Should().BeTrue();
        var ack = world.Publisher.Staged.Should().ContainSingle().Which.Should().BeOfType<TmsOrderCancelled>().Subject;
        ack.DispatchId.Should().Be(Samples.DispatchId);
        ack.ExternalReference.Should().Be("ORT-1");
        var correlation = world.Store.Rows.Should().ContainSingle().Subject;
        correlation.Status.Should().Be(CorrelationStatus.Cancelled, "la correlación refleja la anulación (historia funcional §10.2)");
        correlation.OrtNumber.Should().Be("ORT-1");
    }

    [Theory]
    [InlineData("maria.quispe@unimar.example")]
    [InlineData(null)]
    public async Task El_correo_de_quien_anula_llega_al_adaptador_fuera_de_la_foto_y_no_se_guarda_ni_se_registra(string? email)
    {
        var world = new World(Accept);
        await world.AcceptedOrderAsync();

        await world.Cancellation.CancelAsync(World.Command with { SenderEmail = email }, CancellationToken.None);

        world.Emails.Should().Equal(email);
        string[] traces = [.. world.Photos, .. world.Log.Movements.Select(line => line.ToString()), .. world.Publisher.Staged.Select(ack => JsonSerializer.Serialize(ack, ack.GetType())),
            JsonSerializer.Serialize(world.Cancellations.Rows), JsonSerializer.Serialize(world.Store.Dispatches.Rows), JsonSerializer.Serialize(world.Store.Rows)];
        traces.Should().NotContain(text => text.Contains("maria.quispe", StringComparison.OrdinalIgnoreCase), "es un dato personal (S-34)");
    }

    [Theory]
    [InlineData(Domain.Orders.RejectionOrigin.XmsValidation)]
    [InlineData(Domain.Orders.RejectionOrigin.XmsHomologation)]
    public async Task Un_rechazo_de_XMS_no_se_guarda_y_la_misma_clave_sirve_cuando_se_corrige(Domain.Orders.RejectionOrigin origin)
    {
        var corrected = false;
        var world = new World(call => call.Operation == nameof(OrderAction.Cancel) && !corrected
            ? Task.FromResult<IOrderOutcome>(new OrderRejected("falta.un.dato", "Falta un dato.", origin))
            : Accept(call));
        await world.AcceptedOrderAsync();

        var rejected = await world.Cancellation.CancelAsync(World.Command, CancellationToken.None);
        world.Cancellations.Rows.Should().BeEmpty("la clave es el envío: guardar el rechazo impediría anularlo para siempre");
        world.Log.Movements.Should().ContainSingle("el rechazo sí deja su línea de negocio");
        corrected = true;
        var accepted = await world.Cancellation.CancelAsync(World.Command, CancellationToken.None);

        rejected.Should().Be(new CancellationResult.Rejected("falta.un.dato", "Falta un dato."));
        accepted.Should().Be(new CancellationResult.Accepted("ORT-1"));
    }

    [Fact]
    public async Task Una_anulacion_ya_hecha_se_puede_pedir_con_otra_clave_y_el_tercero_responde()
    {
        var world = new World(Accept);
        await world.AcceptedOrderAsync();
        await world.Cancellation.CancelAsync(World.Command, CancellationToken.None);

        var again = await world.Cancellation.CancelAsync(new CancellationCommand("otra-clave", Samples.DispatchId) { Caller = "sil-api" }, CancellationToken.None);

        again.Should().Be(new CancellationResult.Accepted("ORT-1"), "el TMS dice que ya estaba anulada: 200, no 409");
        world.Calls.Should().HaveCount(2);
        world.Store.Rows.Single().Status.Should().Be(CorrelationStatus.Cancelled);
    }

    [Fact]
    public async Task Una_version_posterior_de_una_orden_anulada_se_descarta_sin_llamar_al_tercero_ni_publicar()
    {
        var world = new World(Accept);
        await world.AcceptedOrderAsync();
        await world.Cancellation.CancelAsync(World.Command, CancellationToken.None);
        world.Calls.Clear();
        world.Publisher.Staged.Clear();
        var discarded = new List<string?>();
        using var listener = DiscardListener(discarded);

        await world.Processor.ProcessAsync(Samples.Request(version: 2), CancellationToken.None);

        world.Calls.Should().BeEmpty("«Anulada» es final: no se reenvía al TMS");
        world.Publisher.Staged.Should().BeEmpty();
        var row = world.Store.Rows.Should().ContainSingle().Subject;
        row.Status.Should().Be(CorrelationStatus.Cancelled);
        row.LastVersion.Value.Should().Be(1);
        discarded.Should().Contain("cancelled", "el descarte se mide con su motivo: no falla en silencio");
    }

    private static System.Diagnostics.Metrics.MeterListener DiscardListener(List<string?> reasons)
    {
        var listener = new System.Diagnostics.Metrics.MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument == Observability.XmsTelemetry.OrdersDiscarded)
                {
                    l.EnableMeasurementEvents(instrument);
                }
            },
        };
#pragma warning disable S107 // La firma del callback de MeterListener tiene cuatro parámetros.
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
        {
            foreach (var tag in tags)
            {
                if (tag.Key == Observability.XmsTelemetry.DiscardReason)
                {
                    lock (reasons)
                    {
                        reasons.Add(tag.Value as string);
                    }
                }
            }
        });
#pragma warning restore S107
        listener.Start();
        return listener;
    }

    [Fact]
    public async Task Un_rechazo_de_la_anulacion_no_cambia_la_correlacion()
    {
        var world = new World(call => call.Operation == nameof(OrderAction.Cancel)
            ? Task.FromResult<IOrderOutcome>(new OrderRejected("lgw.ort06.already_planned", "Programada.", Domain.Orders.RejectionOrigin.Provider))
            : Accept(call));
        await world.AcceptedOrderAsync();

        await world.Cancellation.CancelAsync(World.Command, CancellationToken.None);

        world.Store.Rows.Single().Status.Should().Be(CorrelationStatus.Accepted);
    }

    [Fact]
    public async Task Repetir_la_misma_clave_devuelve_lo_guardado_sin_llamar_otra_vez_al_tercero()
    {
        var world = new World(Accept);
        await world.AcceptedOrderAsync();
        await world.Cancellation.CancelAsync(World.Command, CancellationToken.None);

        var again = await world.Cancellation.CancelAsync(World.Command, CancellationToken.None);

        again.Should().Be(new CancellationResult.Accepted("ORT-1"));
        world.Calls.Should().ContainSingle("ADR-0304 D8.5: la repetición no vuelve a llamar al TMS");
        world.Publisher.Staged.Should().ContainSingle("ni vuelve a publicar el acuse");
    }

    [Fact]
    public async Task La_misma_clave_desde_otro_cliente_es_un_conflicto_sin_llamar_al_tercero()
    {
        var world = new World(Accept);
        await world.AcceptedOrderAsync();
        await world.Cancellation.CancelAsync(World.Command, CancellationToken.None);

        var other = await world.Cancellation.CancelAsync(World.Command with { Caller = "otro-api" }, CancellationToken.None);

        other.Should().BeOfType<CancellationResult.Conflict>("ADR-0308 D5.5: la clave es del cliente que la usó");
        world.Calls.Should().ContainSingle();
        world.Cancellations.Rows.Single().Caller.Should().Be("sil-api");
    }

    [Fact]
    public async Task Un_rechazo_del_tercero_se_guarda_y_se_repite_sin_acuse()
    {
        var world = new World(call => call.Operation == nameof(OrderAction.Cancel)
            ? Task.FromResult<IOrderOutcome>(new OrderRejected("lgw.ort06.already_planned", "La orden\nya fue programada.", Domain.Orders.RejectionOrigin.Provider))
            : Accept(call));
        await world.AcceptedOrderAsync();

        var result = await world.Cancellation.CancelAsync(World.Command, CancellationToken.None);
        var again = await world.Cancellation.CancelAsync(World.Command, CancellationToken.None);

        result.Should().Be(new CancellationResult.Rejected("lgw.ort06.already_planned", "La orden ya fue programada."));
        again.Should().Be(result);
        world.Calls.Should().ContainSingle();
        world.Publisher.Staged.Should().BeEmpty();
    }

    [Fact]
    public async Task Con_el_tercero_caido_responde_no_disponible_y_no_guarda_nada()
    {
        var world = new World(call => call.Operation == nameof(OrderAction.Cancel)
            ? Task.FromException<IOrderOutcome>(new ProviderUnavailableException(Samples.Eco))
            : Accept(call));
        await world.AcceptedOrderAsync();

        var result = await world.Cancellation.CancelAsync(World.Command, CancellationToken.None);

        result.Should().Be(new CancellationResult.Unavailable(Samples.Eco));
        world.Cancellations.Rows.Should().BeEmpty("se puede repetir con la misma clave");
        world.Publisher.Staged.Should().BeEmpty();
    }

    [Fact]
    public async Task Sin_cupo_de_llamadas_responde_no_disponible_con_lo_que_falta_y_no_guarda_nada()
    {
        var quota = new CallQuotaExhaustedException(TimeSpan.FromMinutes(12));
        var world = new World(call => call.Operation == nameof(OrderAction.Cancel)
            ? Task.FromException<IOrderOutcome>(new ProviderUnavailableException(Samples.Eco, new InvalidOperationException("sin cupo", quota)))
            : Accept(call));
        await world.AcceptedOrderAsync();

        var result = await world.Cancellation.CancelAsync(World.Command, CancellationToken.None);

        result.Should().Be(new CancellationResult.Unavailable(Samples.Eco) { QuotaIn = TimeSpan.FromMinutes(12) });
        world.Cancellations.Rows.Should().BeEmpty("se puede repetir con la misma clave");
    }

    [Fact]
    public async Task Un_envio_desconocido_o_no_aceptado_es_un_conflicto_sin_llamar_al_tercero()
    {
        var unknown = new World(Accept);
        (await unknown.Cancellation.CancelAsync(World.Command, CancellationToken.None)).Should().BeOfType<CancellationResult.Conflict>();

        var rejected = new World(_ => Task.FromResult<IOrderOutcome>(new OrderRejected("x", "y", Domain.Orders.RejectionOrigin.Provider)));
        await rejected.AcceptedOrderAsync();
        (await rejected.Cancellation.CancelAsync(World.Command, CancellationToken.None)).Should().BeOfType<CancellationResult.Conflict>();

        unknown.Calls.Should().BeEmpty();
        rejected.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task La_anulacion_aceptada_y_el_conflicto_dejan_su_linea_de_movimiento_con_los_codigos_de_la_orden()
    {
        var world = new World(Accept);
        await world.AcceptedOrderAsync();

        await world.Cancellation.CancelAsync(World.Command, CancellationToken.None);
        await world.Cancellation.CancelAsync(new CancellationCommand("otra", Guid.Parse("0193b5a0-1c2d-7e3f-8a4b-5c6d7e8f9aff")) { Caller = "sil-api" }, CancellationToken.None);

        var lines = world.Log.Movements;
        lines.Should().HaveCount(2);
        var (kind, codes, _) = MovementLines.Parts(lines[0]);
        kind.Should().Be("Orden anulada en eco de pruebas");
        codes.Split(' ').Should().Contain(["ERP-1", "ECO_TEST", "ORT-1"]);
        MovementLines.Parts(lines[1]).Kind.Should().Be("Anulación no procesada en XMS");
        MovementLines.Parts(lines[1]).Codes.Should().Be("0193b5a0-1c2d-7e3f-8a4b-5c6d7e8f9aff");
    }

    [Fact]
    public void El_registro_de_anulacion_exige_una_clave_acotada()
    {
        FluentActions.Invoking(() => CancellationRecord.AcceptedBy((new string('k', 65), Guid.NewGuid(), "sil-api"), null, DateTimeOffset.UnixEpoch))
            .Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => CancellationRecord.AcceptedBy((" ", Guid.NewGuid(), "sil-api"), null, DateTimeOffset.UnixEpoch))
            .Should().Throw<ArgumentException>();
    }
}
