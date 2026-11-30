using FluentAssertions;
using Unimar.Xms.Application.Health;

namespace Unimar.Xms.Application.Test.Adapters;

/// <summary>B-09: el veredicto de disponibilidad; solo el nombre de lo que falla, y nada de LOGAWARE ni del líder.</summary>
public sealed class ReadinessCheckerTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private sealed class Probe(string name, Func<CancellationToken, Task<bool>> run) : IReadinessProbe
    {
        public string Name => name;

        public Task<bool> IsReadyAsync(CancellationToken cancellationToken) => run(cancellationToken);
    }

    private static Probe Up(string name) => new(name, _ => Task.FromResult(true));

    private static Probe Down(string name) => new(name, _ => Task.FromResult(false));

    [Fact]
    public async Task Sin_sondas_esta_lista()
    {
        var verdict = await new ReadinessChecker([]).CheckAsync(Cancel);

        verdict.IsReady.Should().BeTrue();
    }

    [Fact]
    public async Task Con_todas_las_dependencias_arriba_esta_lista()
    {
        var verdict = await new ReadinessChecker([Up("sql"), Up("kafka")]).CheckAsync(Cancel);

        verdict.IsReady.Should().BeTrue();
        verdict.Failing.Should().BeEmpty();
    }

    [Fact]
    public async Task Una_dependencia_caida_la_nombra_y_no_esta_lista()
    {
        var verdict = await new ReadinessChecker([Up("sql"), Down("kafka")]).CheckAsync(Cancel);

        verdict.IsReady.Should().BeFalse();
        verdict.Failing.Should().Equal("kafka");
    }

    [Fact]
    public async Task Una_sonda_que_lanza_cuenta_como_caida_y_no_filtra_el_detalle()
    {
        var boom = new Probe("sql", _ => throw new InvalidOperationException("Password=secreto"));

        var verdict = await new ReadinessChecker([boom, Up("kafka")]).CheckAsync(Cancel);

        verdict.Failing.Should().Equal("sql");
    }

    [Fact]
    public async Task Una_sonda_que_no_responde_a_tiempo_cuenta_como_caida_dentro_del_tope()
    {
        var hung = new Probe("kafka", async token =>
        {
            await Task.Delay(TimeSpan.FromMinutes(5), token);
            return true;
        });
        var started = System.Diagnostics.Stopwatch.StartNew();

        var verdict = await new ReadinessChecker([Up("sql"), hung], TimeSpan.FromMilliseconds(200)).CheckAsync(Cancel);

        verdict.Failing.Should().Equal("kafka");
        started.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Una_sonda_que_ignora_la_cancelacion_tampoco_cuelga_la_comprobacion()
    {
        var stubborn = new Probe("sql", async _ =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), CancellationToken.None);
            return true;
        });

        var verdict = await new ReadinessChecker([stubborn], TimeSpan.FromMilliseconds(200)).CheckAsync(Cancel);

        verdict.Failing.Should().Equal("sql");
    }
}
