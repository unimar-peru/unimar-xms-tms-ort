using System.Diagnostics;
using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>El cupo de llamadas por hora con el adaptador completo: las cuatro llamadas comparten la cuenta y una anulación sin cupo responde al momento.</summary>
public sealed class CupoDeLlamadasTest
{
    private static OrderRequest Cancellation() =>
        Samples.Sent(new JsonObject { ["cliente"] = new JsonObject { ["ruc"] = "20100412447" } }, OrderAction.Cancel);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Una_anulacion_sin_cupo_falla_al_momento_diciendo_cuanto_falta_tambien_si_tenia_que_renovar_la_sesion(bool expiredToken)
    {
        await using var harness = await Harness.StartAsync(new HarnessSettings { Adapter = options => options.Quota.Limit = 5 });
        (await harness.RunAsync(Samples.Sent(Samples.Data()))).Should().BeOfType<OrderAccepted>();
        while (harness.Simulator.State.Arrivals.Count < (expiredToken ? 4 : 5))
        {
            await harness.RunAsync(Cancellation());
        }

        if (expiredToken)
        {
            // La llamada que descubre el 401 es la quinta; renovar la sesión ya no cabe.
            harness.Simulator.State.ExpireAllTokens();
        }

        var clock = Stopwatch.StartNew();

        var error = (await harness.Invoking(h => h.RunAsync(Cancellation())).Should().ThrowAsync<ProviderUnavailableException>()).Which;

        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
        CallQuotaExhaustedException.In(error)!.RetryIn.Should().BeCloseTo(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(35), TimeSpan.FromSeconds(20), "la hora más lo que puede tardar en salir una llamada contada (30 s de turno y 5 de plazo)");
        harness.Simulator.State.Arrivals.Should().HaveCount(5, "la que no cabe no sale");
    }

    [Fact]
    public void Un_cupo_en_el_que_no_cabe_una_orden_no_arranca()
    {
        var options = Samples.Options(o => o.Quota.Limit = Ort06AdapterModule.MaxCallsPerOrder - 1);

        options.Problems().Should().ContainSingle(p => p.StartsWith("Quota:Limit", StringComparison.Ordinal));
    }
}
