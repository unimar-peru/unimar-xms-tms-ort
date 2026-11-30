using FluentAssertions;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Application.Test.Support;

namespace Unimar.Xms.Application.Test.Pipeline;

/// <summary>El tope de tiempo total de una orden (D-035): vence como indisponibilidad reintentable, sin pisar la cancelación de fuera.</summary>
public sealed class OrderDeadlineTest
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(90);

    private static ManualTimeProvider Clock() => new(DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));

    private static OrderDeadline Deadline(TimeProvider clock) => new(Samples.Eco, Limit, clock);

    [Fact]
    public async Task Una_orden_que_termina_antes_del_tope_devuelve_su_resultado()
    {
        var clock = Clock();

        var result = await Deadline(clock).RunAsync(_ => Task.FromResult(7), CancellationToken.None);

        result.Should().Be(7);
        clock.PendingTimers.Should().Be(0, "el temporizador del tope se libera al terminar");
    }

    [Fact]
    public async Task Al_vencer_el_tope_la_orden_falla_como_indisponibilidad_reintentable_con_el_adaptador_y_la_causa()
    {
        var clock = Clock();
        var run = Deadline(clock).RunAsync<int>(async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return 0;
        }, CancellationToken.None);

        clock.Advance(TimeSpan.FromSeconds(89));
        run.IsCompleted.Should().BeFalse("a los 89 s todavía no vence");
        clock.Advance(TimeSpan.FromSeconds(1));

        var thrown = (await FluentActions.Awaiting(() => run).Should().ThrowAsync<ProviderUnavailableException>()).Which;
        thrown.Adapter.Should().Be(Samples.Eco);
        thrown.InnerException.Should().BeAssignableTo<OperationCanceledException>();
    }

    [Fact]
    public async Task El_trabajo_recibe_un_token_que_se_cancela_al_vencer_para_que_corte_la_llamada_en_vuelo()
    {
        var clock = Clock();
        CancellationToken seen = default;
        var run = Deadline(clock).RunAsync<int>(async token =>
        {
            seen = token;
            await Task.Delay(Timeout.Infinite, token);
            return 0;
        }, CancellationToken.None);

        clock.Advance(Limit);
        await FluentActions.Awaiting(() => run).Should().ThrowAsync<ProviderUnavailableException>();

        seen.IsCancellationRequested.Should().BeTrue();
    }

    [Fact]
    public async Task Una_cancelacion_de_fuera_no_se_convierte_en_indisponibilidad()
    {
        var clock = Clock();
        using var outer = new CancellationTokenSource();
        var run = Deadline(clock).RunAsync<int>(async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return 0;
        }, outer.Token);

        await outer.CancelAsync();

        await FluentActions.Awaiting(() => run).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Otro_error_del_trabajo_se_propaga_sin_cambios()
    {
        var clock = Clock();

        var act = () => Deadline(clock).RunAsync<int>(_ => throw new InvalidOperationException("x"), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("x");
    }

    [Fact]
    public async Task El_trabajo_es_obligatorio_y_el_tope_se_expone()
    {
        var deadline = Deadline(Clock());

        deadline.Timeout.Should().Be(Limit);
        await FluentActions.Awaiting(() => deadline.RunAsync<int>(null!, CancellationToken.None)).Should().ThrowAsync<ArgumentNullException>();
    }
}
