using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Application.Test.Support;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Test.Pipeline;

/// <summary>La tubería aplica el <c>OrderTimeout</c> del adaptador a la orden ENTERA (D-035), no solo a cada llamada.</summary>
public sealed class OrderPipelineDeadlineTest
{
    /// <summary>Pasarela lenta: no responde hasta que le cancelan el token (una llamada colgada del tercero).</summary>
    private sealed class HangingGateway : IProviderGateway
    {
        public int Sent { get; private set; }

        public bool Cancelled { get; private set; }

        public async Task<IOrderOutcome> SendAsync(ProviderCall call, ProviderSession session, CancellationToken cancellationToken)
        {
            Sent++;
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Cancelled = true;
                throw;
            }

            return new OrderAccepted("nunca");
        }
    }

    private static (OrderPipeline Pipeline, ManualTimeProvider Clock) Build(IProviderGateway gateway, TimeSpan? orderTimeout, bool withSettings = true)
    {
        var clock = new ManualTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var services = new ServiceCollection();
        if (withSettings)
        {
            services.AddSingleton(new AdapterSettingsCatalog(new XmsOptions
            {
                Adapters = { ["ECO-TST-00"] = new AdapterSettings { Enabled = true, OrderTimeout = orderTimeout ?? TimeSpan.FromSeconds(90) } },
            }));
            services.AddSingleton<TimeProvider>(clock);
        }

        using var provider = services.BuildServiceProvider();
        var runtime = new AdapterRuntime(
            new AdapterRegistry(AdapterCatalog.Registrations), [new TestModule(Samples.Eco, Samples.Components(new ComponentOverrides { Gateway = gateway }))], provider);
        var pipeline = new OrderPipeline(runtime, [new HomologateStep(), new TranslateStep(), new CallProviderStep()], []);
        return (pipeline, clock);
    }

    [Fact]
    public async Task Con_el_tercero_lento_la_orden_termina_como_indisponibilidad_al_vencer_el_tope_y_corta_la_llamada_en_vuelo()
    {
        var gateway = new HangingGateway();
        var (pipeline, clock) = Build(gateway, TimeSpan.FromSeconds(90));
        var run = pipeline.RunAsync(Samples.Request(), CancellationToken.None);

        clock.Advance(TimeSpan.FromSeconds(90));

        await FluentActions.Awaiting(() => run).Should().ThrowAsync<ProviderUnavailableException>();
        gateway.Sent.Should().Be(1);
        gateway.Cancelled.Should().BeTrue("el token ligado corta la llamada colgada");
    }

    [Fact]
    public async Task Una_orden_dentro_del_tope_no_se_toca()
    {
        var gateway = new DelegateGateway();
        var (pipeline, _) = Build(gateway, TimeSpan.FromSeconds(90));

        var outcome = await pipeline.RunAsync(Samples.Request(), CancellationToken.None);

        outcome.Should().BeOfType<OrderAccepted>();
    }

    [Fact]
    public async Task Sin_catalogo_de_configuracion_no_hay_tope_de_orden()
    {
        var gateway = new HangingGateway();
        var (pipeline, clock) = Build(gateway, null, withSettings: false);
        using var cancel = new CancellationTokenSource();
        var run = pipeline.RunAsync(Samples.Request(), cancel.Token);

        clock.Advance(TimeSpan.FromHours(1));
        run.IsCompleted.Should().BeFalse();
        await cancel.CancelAsync();

        await FluentActions.Awaiting(() => run).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task El_plazo_del_manejador_que_cancela_desde_fuera_sigue_siendo_cancelacion()
    {
        var gateway = new HangingGateway();
        var (pipeline, _) = Build(gateway, TimeSpan.FromSeconds(90));
        using var handler = new CancellationTokenSource();
        var run = pipeline.RunAsync(Samples.Request(), handler.Token);

        await handler.CancelAsync();

        await FluentActions.Awaiting(() => run).Should().ThrowAsync<OperationCanceledException>();
    }
}
