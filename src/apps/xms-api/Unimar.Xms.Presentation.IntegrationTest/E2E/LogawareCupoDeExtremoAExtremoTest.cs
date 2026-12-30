using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Serilog.Events;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Presentation.Endpoints.Tms;
using TestUms = Unimar.Xms.Presentation.IntegrationTest.Support.TestUms;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Presentation.IntegrationTest.E2E;

/// <summary>
/// El cupo de llamadas a LOGAWARE de extremo a extremo, con Kafka y SQL Server REALES, el host completo y el simulador, con la hora comprimida: la
/// primera orden sale sin espera, las demás esperan más que <c>max.poll.interval.ms</c>, el tope de la orden y el plazo del manejador, y salen solas, en
/// orden y sin gastar un intento. Sin Docker, la prueba se salta con el motivo.
/// </summary>
[Collection(LogawareQuotaBrokerCollection.Name)]
public sealed class LogawareCupoDeExtremoAExtremoTest(LogawareQuotaBrokerEnvironment broker)
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private void Require() => Assert.SkipUnless(broker.IsAvailable, broker.UnavailableReason);

    private async Task<int> AcceptedAsync(IReadOnlyCollection<string> orders)
    {
        await using var db = broker.CreateContext();
        return (await db.Correlations.AsNoTracking().Where(c => c.Status == CorrelationStatus.Accepted).ToListAsync(Cancel)).Count(c => orders.Contains(c.OrderId.Value));
    }

    private async Task WaitForAcceptedAsync(IReadOnlyCollection<string> orders, TimeSpan patience)
    {
        var deadline = DateTime.UtcNow + patience;
        while (await AcceptedAsync(orders) < orders.Count)
        {
            DateTime.UtcNow.Should().BeBefore(deadline, $"las {orders.Count} órdenes deben terminar aceptadas (van {await AcceptedAsync(orders)})");
            await Task.Delay(100, Cancel);
        }
    }

    [Fact]
    public async Task Las_ordenes_que_no_caben_en_el_cupo_esperan_su_turno_y_salen_solas_sin_DLQ_ni_reintentos_y_una_anulacion_no_espera_con_ellas()
    {
        Require();
        var first = LogawareSeeds.Issued(LogawareSeeds.NewOrderId(), LogawareSeeds.Erp("ACC"), 1);
        await broker.PublishAsync(first);
        await WaitForAcceptedAsync([first.Order], TimeSpan.FromSeconds(30));
        var started = DateTime.UtcNow;
        var erps = Enumerable.Range(0, 2).Select(_ => LogawareSeeds.Erp("ACC")).ToList();
        var waiting = erps.Select(erp => LogawareSeeds.Issued(LogawareSeeds.NewOrderId(), erp, 1)).ToList();
        foreach (var sil in waiting)
        {
            await broker.PublishAsync(sil);
        }

        // La primera orden gastó 3 de 6 (LO-01, CLI-01 y ORT-06): no caben las 5 que puede necesitar otra, pero sí una anulación.
        await Task.Delay(TimeSpan.FromSeconds(5), Cancel);
        (await AcceptedAsync([.. waiting.Select(w => w.Order)])).Should().Be(0, "no queda cupo para una orden entera");
        var cancelling = System.Diagnostics.Stopwatch.StartNew();
        (await CancelAsync(first.MessageId)).Should().Be(HttpStatusCode.OK, "la anulación usa el cupo que las órdenes dejan libre");
        cancelling.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));

        await WaitForAcceptedAsync([.. waiting.Select(w => w.Order)], TimeSpan.FromSeconds(100));

        (DateTime.UtcNow - started).Should().BeGreaterThan(LogawareQuotaBrokerEnvironment.Limits.MaxPollInterval, "la espera superó el plazo con que el bróker expulsa a un consumidor mudo");
        var state = broker.Simulator.State;
        state.MostArrivalsIn(LogawareQuotaBrokerEnvironment.Limits.Quota.Window).Should().BeLessThanOrEqualTo(6, "ninguna ventana supera el cupo");
        state.Orders.Where(o => erps.Contains(o.ErpCodigo)).OrderBy(o => o.Number, StringComparer.Ordinal).Select(o => o.ErpCodigo).Should().Equal(erps, "salen en el orden en que llegaron");
        foreach (var sil in waiting)
        {
            broker.ReadUntilEnd(LogawareBrokerEnvironment.LogawareDeadLetterTopic, sil.Order).Should().BeEmpty();
        }

        var lines = broker.Host!.Sink.Events.Select(e => (e.Level, Text: e.RenderMessage())).ToList();
        lines.Should().Contain(l => l.Level == LogEventLevel.Warning && l.Text.Contains("Espera cupo de llamadas", StringComparison.Ordinal));
        lines.Should().Contain(l => l.Text.Contains("Hay cupo de llamadas", StringComparison.Ordinal));
        lines.Should().NotContain(l => l.Text.Contains("fallo de infraestructura", StringComparison.Ordinal) || l.Text.Contains("se abre el interruptor", StringComparison.Ordinal), "esperar cupo no es un intento fallido");
        lines.Count(l => l.Text.Contains("el grupo xms-lgw-ort-06 cede", StringComparison.Ordinal)).Should().Be(0, "el bróker no expulsó al consumidor");
    }

    private async Task<HttpStatusCode> CancelAsync(Guid dispatch)
    {
        using var client = broker.Host!.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, OrderCancellationEndpoints.Path.TrimStart('/'))
        {
            Content = JsonContent.Create(new { dispatchId = dispatch, serviceOrderCode = "OS-1", action = "C", senderEmail = Unimar.Xms.TestSupport.SilPhoto.CancellerEmail }),
        };
        request.Headers.Add(OrderCancellationEndpoints.IdempotencyKeyHeader, dispatch.ToString("D"));
        request.Headers.Authorization = TestUms.Bearer();
        using var response = await client.SendAsync(request, Cancel);
        return response.StatusCode;
    }
}
