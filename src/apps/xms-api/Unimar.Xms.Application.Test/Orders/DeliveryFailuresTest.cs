using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Test.Support;

namespace Unimar.Xms.Application.Test.Orders;

public sealed class DeliveryFailuresTest
{
    [Theory]
    [InlineData(true, "xms.delivery.permanent")]
    [InlineData(false, "xms.delivery.exhausted")]
    public async Task Deja_el_acuse_failed_con_la_traza_de_la_entrega_en_su_propia_transaccion(bool permanent, string code)
    {
        var publisher = new RecordingPublisher();
        var outbox = new AcknowledgementOutbox(publisher, new InMemoryCorrelationStore(), new FixedTime(DateTimeOffset.UnixEpoch));
        var failures = new DeliveryFailures(new InMemoryShortTransaction(), outbox, NullLogger<DeliveryFailures>.Instance);
        var dispatch = Samples.Request().Dispatch!;

        await failures.RecordAsync(new DeadLetteredDelivery(dispatch, new AcknowledgementTrace(Samples.Eco, Samples.Tx), permanent), CancellationToken.None);

        var failed = publisher.Staged.Should().ContainSingle().Which.Should().BeOfType<TmsOrderFailed>().Subject;
        failed.DispatchId.Should().Be(Samples.DispatchId);
        failed.ReasonCode.Should().Be(code);
        failed.OccurredAt.Should().Be(DateTimeOffset.UnixEpoch);
        publisher.Traces.Single().Should().Be(new AcknowledgementTrace(Samples.Eco, Samples.Tx));
    }
}
