using System.Text;
using FluentAssertions;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Tools.DlqReplay.Replay;

namespace Unimar.Xms.Tools.DlqReplay.Test;

public sealed class ReplayRunnerTest
{
    private static readonly ReplayRun Run = new("run000000001", new FixedClock(Letters.Noon));
    private static readonly AdapterCode Adapter = AdapterCode.Parse("LGW-ORT-06");

    private static ReplayOptions Options(bool execute, int limit = 10, ReplayFilter? filter = null) =>
        new(Adapter, execute, limit, filter ?? new ReplayFilter { Orders = new HashSet<string> { "ORD-1", "ORD-2", "ORD-3" } });

    private static async Task<(ReplaySummary Summary, FakePublisher Publisher, FakeLog Log, FakeSource Source)> RunAsync(
        ReplayOptions options, FakePublisher? publisher = null, params DeadLetter[] letters)
    {
        var source = new FakeSource(letters);
        publisher ??= new FakePublisher();
        var log = new FakeLog();
        var summary = await new ReplayRunner(source, publisher, log).RunAsync(options, Run, TestContext.Current.CancellationToken);
        return (summary, publisher, log, source);
    }

    [Fact]
    public async Task Lee_la_cola_de_errores_del_adaptador_derivada_de_su_codigo_y_el_rango_pedido()
    {
        var filter = new ReplayFilter { FromOffset = 3, ToOffset = 8 };

        var (_, _, _, source) = await RunAsync(Options(false, filter: filter));

        source.Topic.Should().Be("dlq.xms-lgw-ort-06");
        source.Range.Should().Be(new OffsetRange(3, 8));
    }

    [Fact]
    public async Task El_simulacro_no_publica_nada_pero_lista_y_cuenta_lo_que_se_repetiria()
    {
        var (summary, publisher, log, _) = await RunAsync(Options(false), null, Letters.Valid("ORD-1", 0), Letters.Valid("ORD-2", 1), Letters.Valid("ORD-9", 2));

        publisher.Published.Should().BeEmpty("sin --ejecutar no se publica");
        summary.Executed.Should().BeFalse();
        summary.Read.Should().Be(3);
        summary.Replayed.Should().Be(2);
        summary.SkippedTotal.Should().Be(1);
        summary.Skipped[SkipReason.OutsideFilter].Should().Be(1);
        log.Entries.Should().OnlyContain(e => e.Mode == "simulado" && e.Destination == null);
    }

    [Fact]
    public async Task La_ejecucion_publica_en_orden_hacia_el_topic_de_origen_con_la_misma_clave_y_la_marca()
    {
        var (summary, publisher, log, _) = await RunAsync(
            Options(true), null, Letters.Valid("ORD-1", 0, version: 1), Letters.Valid("ORD-2", 1), Letters.Valid("ORD-1", 2, version: 2));

        summary.Executed.Should().BeTrue();
        summary.Replayed.Should().Be(3);
        publisher.Published.Select(p => p.Topic).Should().OnlyContain(t => t == "sil.job.event");
        publisher.Published.Select(p => Encoding.UTF8.GetString(p.Message.Key)).Should().Equal("ORD-1", "ORD-2", "ORD-1");
        publisher.Published.Select(p => Encoding.UTF8.GetString(p.Message.Value!)).Should().Equal(
            Letters.Body("ORD-1", 1), Letters.Body("ORD-2", 1), Letters.Body("ORD-1", 2));
        publisher.Published.Should().OnlyContain(p => p.Message.Headers.Any(h => h.Name == "xms-replay"));
        log.Entries.Should().HaveCount(3).And.OnlyContain(e => e.Mode == "republicado" && e.Destination != null);
        log.Entries[0].Should().BeEquivalentTo(new ReplayEntry("republicado", "ORD-1", "ERP-1", "TX-2026-AAAA0001", new DeliveryRecord("dlq.xms-lgw-ort-06", 0, 0), new DeliveryRecord("sil.job.event", 2, 101)));
    }

    [Fact]
    public async Task El_tope_detiene_la_ejecucion_y_no_lee_mas_de_lo_necesario()
    {
        var letters = Enumerable.Range(0, 5).Select(i => Letters.Valid("ORD-1", i, version: i + 1)).ToArray();

        var (summary, publisher, _, source) = await RunAsync(Options(true, limit: 2), null, letters);

        publisher.Published.Should().HaveCount(2);
        summary.Replayed.Should().Be(2);
        summary.LimitReached.Should().BeTrue();
        source.Delivered.Should().Be(2, "tras alcanzar el tope no se lee el siguiente");
        publisher.Published.Select(p => Encoding.UTF8.GetString(p.Message.Value!)).Should().Equal(Letters.Body("ORD-1", 1), Letters.Body("ORD-1", 2));
    }

    [Fact]
    public async Task El_tope_tambien_rige_en_el_simulacro()
    {
        var letters = Enumerable.Range(0, 5).Select(i => Letters.Valid("ORD-1", i, version: i + 1)).ToArray();

        var (summary, _, log, _) = await RunAsync(Options(false, limit: 3), null, letters);

        summary.Replayed.Should().Be(3);
        summary.LimitReached.Should().BeTrue();
        log.Entries.Should().HaveCount(3);
    }

    [Fact]
    public async Task Los_mensajes_veneno_se_omiten_con_su_motivo_y_no_se_publican()
    {
        var poison = Letters.Valid("ORD-1", 1) with { Value = Letters.Bytes("{esto no es json") };

        var (summary, publisher, _, _) = await RunAsync(Options(true), null, Letters.Valid("ORD-1", 0), poison, Letters.Valid("ORD-1", 2));

        publisher.Published.Should().HaveCount(2);
        summary.Skipped[SkipReason.UnreadableBody].Should().Be(1);
    }

    [Fact]
    public async Task Si_el_broker_no_confirma_se_detiene_ahi_y_no_salta_al_siguiente_mensaje()
    {
        var (summary, publisher, log, source) = await RunAsync(
            Options(true), new FakePublisher(failAt: 1), Letters.Valid("ORD-1", 0), Letters.Valid("ORD-1", 1, version: 2), Letters.Valid("ORD-1", 2, version: 3));

        publisher.Published.Should().HaveCount(1);
        summary.Replayed.Should().Be(1);
        summary.Succeeded.Should().BeFalse();
        summary.Failure.Should().Contain("ORD-1").And.Contain("0@1").And.Contain("sin confirmación");
        log.Entries.Should().HaveCount(1, "lo no publicado no consta como repetido");
        source.Delivered.Should().Be(2, "no se sigue leyendo tras el fallo");
    }

    [Fact]
    public async Task Sin_mensajes_el_resumen_es_cero_y_correcto()
    {
        var (summary, _, _, _) = await RunAsync(Options(true));

        summary.Read.Should().Be(0);
        summary.Replayed.Should().Be(0);
        summary.Succeeded.Should().BeTrue();
        summary.LimitReached.Should().BeFalse();
    }

    [Fact]
    public async Task El_registro_no_lleva_saltos_de_linea_ni_mas_de_64_caracteres_de_un_valor_del_mensaje()
    {
        var evil = "ERP\r\nFORJADO-" + new string('x', 200);
        var letter = Letters.Valid("ORD-1") with
        {
            Value = Letters.Bytes(System.Text.Json.JsonSerializer.Serialize(new { job = new { id = "ORD-1" }, sentRequest = new { version = 1 }, sentOrder = new { id = "ORD-1", code = evil } })),
        };

        var (_, _, log, _) = await RunAsync(Options(true), null, letter);

        log.Entries.Single().ErpCode.Should().NotContain("\n").And.NotContain("\r");
        log.Entries.Single().ErpCode!.Length.Should().BeLessThanOrEqualTo(64);
        Sanitizer.Clean(null).Should().BeEmpty();
    }

    [Fact]
    public async Task Una_cancelacion_se_propaga_sin_publicar_mas()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var runner = new ReplayRunner(new FakeSource(Letters.Valid("ORD-1")), new FakePublisher(), new FakeLog());

        var act = () => runner.RunAsync(Options(true), Run, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
