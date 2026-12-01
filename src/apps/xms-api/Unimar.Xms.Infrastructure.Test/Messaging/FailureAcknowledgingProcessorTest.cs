using System.Text;
using Confluent.Kafka;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;
using Unimar.Xms.Infrastructure.Messaging;

namespace Unimar.Xms.Infrastructure.Test.Messaging;

/// <summary>D-057: el acuse failed sale justo cuando la política de la shell manda la entrega a la DLQ, y solo entonces.</summary>
public sealed class FailureAcknowledgingProcessorTest
{
    private const string Group = "xms-eco-tst-00";
    private static readonly Guid DispatchId = Guid.Parse("0193b5a0-1c2d-7e3f-8a4b-5c6d7e8f9a03");

    private static ConsumeResult<string, byte[]> Record(string target = "ECO_TEST", string type = "sil.job.service-order-sent", long offset = 7)
    {
        var body = $$$$"""
            {"schemaVersion":1,"job":{"id":"0193a0c4-2b7d-7e51-8a64-1f2e3d4c5b6a"},"sentRequest":{"version":1},"sentOrder":{"id":"ORD-1","code":"OS-1"},
             "dispatch":{"sequence":1,"targetSystem":{"code":"{{{{target}}}}","mdmReferenceId":"0193b500-7c2e-7a10-8b3c-4d5e6f708501"}}}
            """;
        var headers = new Headers
        {
            { "ce_id", Encoding.UTF8.GetBytes(DispatchId.ToString("D")) },
            { "ce_type", Encoding.UTF8.GetBytes(type) },
            { "baggage", "unimar.transaction.id=TX-2026-ABCDEFGH"u8.ToArray() },
        };
        return new ConsumeResult<string, byte[]>
        {
            Topic = "sil.job.event", Partition = new Partition(0), Offset = new Offset(offset),
            Message = new Message<string, byte[]> { Key = "k", Value = Encoding.UTF8.GetBytes(body), Headers = headers },
        };
    }

    private static (FailureAcknowledgingProcessor Processor, Recording Recording, Throwing Inner) Build()
    {
        var recording = new Recording();
        var services = new ServiceCollection();
        services.AddSingleton<IResultPublisher>(recording);
        services.AddSingleton<ICorrelationStore>(recording);
        services.AddSingleton<IShortTransaction>(recording);
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddScoped<AcknowledgementOutbox>();
        services.AddScoped<DeliveryFailures>();
        var provider = services.BuildServiceProvider();
        var policy = new DeadLetterPolicy(new XmsFailureClassifier([]), Options.Create(new KafkaOptions { InPlaceRetries = 3, InfrastructureProbeLimit = 2 }));
        var acknowledger = new DeadLetterAcknowledger(policy, provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<DeadLetterAcknowledger>.Instance);
        var inner = new Throwing();
        return (new FailureAcknowledgingProcessor(inner, acknowledger), recording, inner);
    }

    private static async Task FailAsync(FailureAcknowledgingProcessor processor, ConsumeResult<string, byte[]> record, int times)
    {
        for (var attempt = 1; attempt <= times; attempt++)
        {
            var run = () => processor.ProcessAsync(Group, record, attempt, CancellationToken.None);
            await run.Should().ThrowAsync<Exception>("el decorador relanza siempre: la DLQ la decide el bloque");
        }
    }

    [Fact]
    public async Task Un_fallo_permanente_deja_el_acuse_failed_permanente_en_el_primer_intento()
    {
        var (processor, recording, inner) = Build();
        inner.Error = new PermanentOrderException("order.id.invalid");

        await FailAsync(processor, Record(), 1);

        var failed = recording.Staged.Should().ContainSingle().Which.Should().BeOfType<TmsOrderFailed>().Subject;
        failed.DispatchId.Should().Be(DispatchId);
        failed.ReasonCode.Should().Be(TmsOrderAcknowledgementFactory.PermanentCode);
        failed.ServiceOrderCode.Should().Be("OS-1");
        recording.Traces.Single().Transaction.Value.Should().Be("TX-2026-ABCDEFGH");
        recording.Saves.Should().Be(1);
    }

    [Fact]
    public async Task Un_fallo_de_la_orden_solo_acusa_cuando_se_agota_el_techo_de_reintentos()
    {
        var (processor, recording, inner) = Build();
        inner.Error = new InvalidOperationException("fallo de la orden");

        await FailAsync(processor, Record(), 3);
        recording.Staged.Should().BeEmpty("la ejecución inicial y dos reintentos aún no agotan el techo de 3");

        await FailAsync(processor, Record(), 1);
        recording.Staged.Should().ContainSingle().Which.ReasonCode.Should().Be(TmsOrderAcknowledgementFactory.ExhaustedCode);
    }

    [Fact]
    public async Task La_infraestructura_caida_acusa_al_agotar_su_limite_propio()
    {
        var (processor, recording, inner) = Build();
        inner.Error = new ProviderUnavailableException(AdapterCode.Parse("ECO-TST-00"));

        await FailAsync(processor, Record(), 1);
        recording.Staged.Should().BeEmpty();
        await FailAsync(processor, Record(), 1);

        recording.Staged.Should().ContainSingle().Which.ReasonCode.Should().Be(TmsOrderAcknowledgementFactory.ExhaustedCode);
    }

    [Fact]
    public async Task Un_exito_olvida_la_cuenta_de_intentos()
    {
        var (processor, recording, inner) = Build();
        inner.Error = new InvalidOperationException("fallo de la orden");
        await FailAsync(processor, Record(), 3);

        inner.Error = null;
        await processor.ProcessAsync(Group, Record(), 4, CancellationToken.None);
        inner.Error = new InvalidOperationException("otra vez");
        await FailAsync(processor, Record(), 3);

        recording.Staged.Should().BeEmpty();
    }

    [Theory]
    [InlineData("OTRO_TMS", "sil.job.service-order-sent")]
    [InlineData("ECO_TEST", "sil.job.otra-cosa")]
    public async Task Un_envio_ajeno_o_que_no_es_ServiceOrderSent_no_tiene_a_quien_acusar(string target, string type)
    {
        var (processor, recording, inner) = Build();
        inner.Error = new PermanentOrderException("x");

        await FailAsync(processor, Record(target, type), 1);

        recording.Staged.Should().BeEmpty();
    }

    [Fact]
    public async Task Si_el_acuse_no_se_puede_dejar_la_entrega_va_igual_a_la_DLQ_con_su_error_original()
    {
        var (processor, recording, inner) = Build();
        inner.Error = new PermanentOrderException("original");
        recording.FailOnSave = true;

        var run = () => processor.ProcessAsync(Group, Record(), 1, CancellationToken.None);

        await run.Should().ThrowAsync<PermanentOrderException>().WithMessage("original");
    }

    private sealed class Throwing : IKafkaRecordProcessor
    {
        public Exception? Error { get; set; }

        public Task<bool> ProcessAsync(string group, ConsumeResult<string, byte[]> record, int attempt, CancellationToken cancellationToken) =>
            Error is null ? Task.FromResult(false) : Task.FromException<bool>(Error);
    }

    private sealed class Recording : IResultPublisher, ICorrelationStore, IShortTransaction
    {
        public List<TmsOrderAcknowledgement> Staged { get; } = [];

        public List<AcknowledgementTrace> Traces { get; } = [];

        public int Saves { get; private set; }

        public bool FailOnSave { get; set; }

        public void Stage(TmsOrderAcknowledgement acknowledgement, AcknowledgementTrace trace)
        {
            Staged.Add(acknowledgement);
            Traces.Add(trace);
        }

        public Task<OrderCorrelation?> FindAsync(AdapterCode adapter, OrderId orderId, CancellationToken cancellationToken) => Task.FromResult<OrderCorrelation?>(null);

        public void Add(OrderCorrelation correlation)
        {
        }

        public Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            Saves++;
            return FailOnSave ? Task.FromException(new InvalidOperationException("base caída")) : Task.CompletedTask;
        }

        public Task RunAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken) => work(cancellationToken);

        public Task<bool> RunOnceAsync(OrderRequest request, Func<CancellationToken, Task> work, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
