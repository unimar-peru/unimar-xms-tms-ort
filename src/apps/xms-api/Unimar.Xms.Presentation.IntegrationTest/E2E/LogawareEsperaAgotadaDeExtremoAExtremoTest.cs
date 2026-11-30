using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Serilog.Events;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Presentation.IntegrationTest.E2E;

/// <summary>
/// D-034 de extremo a extremo, con Kafka y SQL Server REALES, el host completo y el simulador: el limitador agota <c>MaxWait</c> (0,3 s,
/// con tiempos comprimidos por configuración) y la orden va al reintento en sitio (D-008) SIN que venza el manejador (20 s, mayor que
/// espera + plazo HTTP + margen): termina aceptada, una sola vez en LOGAWARE y sin pasar por la DLQ. Sin Docker, la prueba se salta con el motivo.
/// </summary>
[Collection(LogawareWaitExhaustedBrokerCollection.Name)]
public sealed class LogawareEsperaAgotadaDeExtremoAExtremoTest(LogawareWaitExhaustedBrokerEnvironment broker)
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private void Require() => Assert.SkipUnless(broker.IsAvailable, broker.UnavailableReason);

    [Fact]
    public async Task Si_el_limitador_agota_MaxWait_la_orden_va_al_reintento_en_sitio_sin_que_venza_el_manejador_y_termina_aceptada()
    {
        Require();
        broker.Host!.Sink.Clear();
        var order = LogawareSeeds.NewOrderId();
        var erp = LogawareSeeds.Erp("ACC");
        var started = DateTime.UtcNow;
        await broker.PublishAsync(LogawareSeeds.Issued(order, erp, 1));

        var deadline = started + BrokerEnvironment.Patience;
        CorrelationStatus? status = null;
        while (status != CorrelationStatus.Accepted)
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "la orden debe terminar aceptada pese a esperar por su turno");
            await using var db = broker.CreateContext();
            status = (await db.Correlations.AsNoTracking().ToListAsync(Cancel)).SingleOrDefault(c => c.OrderId.Value == order)?.Status;
            await Task.Delay(100, Cancel);
        }

        var elapsed = DateTime.UtcNow - started;
        var limits = LogawareWaitExhaustedBrokerEnvironment.Limits;
        var events = broker.Host.Sink.Events.ToList();
        events.Should().Contain(
            e => e.Level == LogEventLevel.Warning && e.RenderMessage().Contains("agotó el tope", StringComparison.Ordinal),
            "el limitador agotó MaxWait y lo dijo antes de fallar como indisponibilidad clasificada");
        elapsed.Should().BeLessThan(limits.HandlerTimeout, "el manejador no llegó a su plazo: el reintento en sitio fue el de la espera agotada");
        broker.Simulator.State.Find(erp)!.Submissions.Should().Be(1, "la orden se creó una sola vez en LOGAWARE");
        broker.ReadUntilEnd(LogawareBrokerEnvironment.LogawareDeadLetterTopic, order).Should().BeEmpty("no hubo mensaje envenenado: la espera agotada se reintentó y terminó");
    }
}
