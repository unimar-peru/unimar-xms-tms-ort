using System.Text;
using Confluent.Kafka;
using FluentAssertions;
using Unimar.Xms.Tools.DlqReplay.Kafka;
using Unimar.Xms.Tools.DlqReplay.Replay;

namespace Unimar.Xms.Tools.DlqReplay.IntegrationTest;

/// <summary>
/// La herramienta contra un Kafka REAL: misma clave y cabeceras preservadas, marca <c>xms-replay</c>, simulacro que no publica,
/// tope respetado, orden por clave y mensajes veneno omitidos. La cola de errores nunca se modifica. Sin Docker, cada prueba se salta.
/// </summary>
[Collection(KafkaCollection.Name)]
public sealed class DlqReplayKafkaTest(KafkaEnvironment kafka)
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private static readonly byte[] Binary = [0xFF, 0x00, 0xFE, 0x10];

    private void Require() => Assert.SkipUnless(kafka.IsAvailable, kafka.UnavailableReason);

    private static string NewOrder() => $"ORD-{Guid.NewGuid():N}";

    // Un ServiceOrderSent mínimo (D-055): el expediente (la clave) y la orden comparten id en estas pruebas.
    private static string Body(string order, long version, string erp) =>
        $$$"""{"job":{"id":"{{{order}}}"},"sentRequest":{"version":{{{version}}}},"sentOrder":{"id":"{{{order}}}","code":"{{{erp}}}"}}""";

    private static Headers DeadLetterHeaders(string version) => new()
    {
        { "ce_specversion", "1.0"u8.ToArray() },
        { "ce_id", Encoding.UTF8.GetBytes(Guid.NewGuid().ToString("D")) },
        { "ce_source", "sil"u8.ToArray() },
        { "ce_type", "sil.job.service-order-sent"u8.ToArray() },
        { "ce_time", "2026-11-18T12:00:00Z"u8.ToArray() },
        { "content-type", "application/json"u8.ToArray() },
        { "traceparent", "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01"u8.ToArray() },
        { "baggage", Encoding.UTF8.GetBytes("unimar.transaction.id=TX-2026-INTE0001") },
        { "unimar.transaction.id", "TX-2026-INTE0001"u8.ToArray() },
        { "bin", Binary },
        { "v", Encoding.UTF8.GetBytes(version) },
        { "unimar.dlq.group", "xms-tst-aaa-01"u8.ToArray() },
        { "unimar.dlq.error", "boom"u8.ToArray() },
        { "unimar.dlq.attempts", "4"u8.ToArray() },
        { ReplayPlanner.SourceTopicHeader, Encoding.UTF8.GetBytes(KafkaEnvironment.OriginTopic) },
    };

    private sealed record Spec(string Order, long Version, string Erp, DateTime? At = null);

    private async Task<DeliveryResult<byte[], byte[]>> DeadLetterAsync(string adapter, Spec spec) =>
        await kafka.ProduceAsync(
            KafkaEnvironment.DeadLetterTopic(adapter),
            new KafkaEnvironment.Record(Encoding.UTF8.GetBytes(spec.Order), Encoding.UTF8.GetBytes(Body(spec.Order, spec.Version, spec.Erp)), DeadLetterHeaders(spec.Version.ToString()), spec.At));

    private async Task<(int Code, string Output, string Error)> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var env = ToolEnvironment.System() with { Variables = kafka.Variables(), Output = output, Error = error, OpenLog = _ => TextWriter.Null };
        var code = await ToolApp.RunAsync(args, env, Cancel);
        return (code, output.ToString(), error.ToString());
    }

    private IReadOnlyList<ConsumeResult<byte[], byte[]>> OriginOf(string order) =>
        [.. kafka.ReadAll(KafkaEnvironment.OriginTopic).Where(r => KafkaEnvironment.Text(r.Message.Key) == order)];

    [Fact]
    public async Task La_orden_se_republica_con_la_misma_clave_el_mismo_cuerpo_y_todas_las_cabeceras_mas_la_marca()
    {
        Require();
        var (adapter, order, erp) = ("TST-AAA-01", NewOrder(), $"ERP-{Guid.NewGuid():N}"[..20]);
        await kafka.EnsureDeadLetterTopicAsync(adapter);
        var dead = await DeadLetterAsync(adapter, new Spec(order, 1, erp));

        var (code, output, _) = await RunAsync("--adaptador", adapter, "--ejecutar", "--erp-codigo", erp);

        code.Should().Be(0);
        var replayed = OriginOf(order).Should().ContainSingle().Subject;
        replayed.Message.Key.Should().Equal(Encoding.UTF8.GetBytes(order));
        replayed.Message.Value.Should().Equal(Encoding.UTF8.GetBytes(Body(order, 1, erp)));
        var sent = replayed.Message.Headers.ToDictionary(h => h.Key, h => h.GetValueBytes());
        foreach (var name in new[] { "ce_specversion", "ce_id", "ce_source", "ce_type", "ce_time", "content-type", "traceparent", "baggage", "unimar.transaction.id", "bin", "v" })
        {
            sent[name].Should().Equal(dead.Message.Headers.GetLastBytes(name), $"la cabecera {name} se conserva con sus bytes");
        }

        sent.Keys.Should().NotContain(k => k.StartsWith("unimar.dlq.", StringComparison.Ordinal));
        KafkaEnvironment.Text(sent["xms-replay"]).Should().MatchRegex($@"^run=[0-9a-f]{{12}};at=\d{{4}}-\d\d-\d\dT[\d:.]+Z;dlq={KafkaEnvironment.DeadLetterTopic(adapter)}\[0\]@{dead.Offset.Value}$");
        output.Should().Contain($"republicado: orden={order} erpCodigo={erp} transactionId=TX-2026-INTE0001").And.Contain("Republicados=1");
    }

    [Fact]
    public async Task La_cola_de_errores_queda_intacta_tras_repetir()
    {
        Require();
        var (adapter, order, erp) = ("TST-AAB-01", NewOrder(), "ERP-INTACTA");
        await kafka.EnsureDeadLetterTopicAsync(adapter);
        await DeadLetterAsync(adapter, new Spec(order, 1, erp));
        await DeadLetterAsync(adapter, new Spec(order, 2, erp));
        var before = kafka.ReadAll(KafkaEnvironment.DeadLetterTopic(adapter)).Select(r => (r.Offset.Value, KafkaEnvironment.Text(r.Message.Value), r.Message.Headers.Count)).ToList();

        await RunAsync("--adaptador", adapter, "--ejecutar", "--orden", order);

        var after = kafka.ReadAll(KafkaEnvironment.DeadLetterTopic(adapter)).Select(r => (r.Offset.Value, KafkaEnvironment.Text(r.Message.Value), r.Message.Headers.Count)).ToList();
        after.Should().Equal(before, "la herramienta no borra ni modifica ni añade nada a la cola de errores");
    }

    [Fact]
    public async Task El_simulacro_no_publica_nada_aunque_haya_candidatos()
    {
        Require();
        var (adapter, order) = ("TST-AAC-01", NewOrder());
        await kafka.EnsureDeadLetterTopicAsync(adapter);
        await DeadLetterAsync(adapter, new Spec(order, 1, "ERP-DRY"));

        var (code, output, _) = await RunAsync("--adaptador", adapter, "--orden", order);

        code.Should().Be(0);
        OriginOf(order).Should().BeEmpty("sin --ejecutar no se publica");
        output.Should().Contain("simulacro").And.Contain($"simulado: orden={order}").And.Contain("Se republicarían (simulacro)=1");
    }

    [Fact]
    public async Task El_tope_se_respeta_y_se_repiten_los_primeros_en_orden_de_posicion()
    {
        Require();
        var (adapter, erp) = ("TST-AAD-01", "ERP-TOPE");
        await kafka.EnsureDeadLetterTopicAsync(adapter);
        var orders = Enumerable.Range(0, 5).Select(_ => NewOrder()).ToList();
        foreach (var order in orders)
        {
            await DeadLetterAsync(adapter, new Spec(order, 1, erp));
        }

        var (code, output, _) = await RunAsync("--adaptador", adapter, "--ejecutar", "--erp-codigo", erp, "--tope", "2");

        code.Should().Be(0);
        orders.Select(o => OriginOf(o).Count).Should().Equal(1, 1, 0, 0, 0);
        output.Should().Contain("Republicados=2").And.Contain("Tope alcanzado");
    }

    [Fact]
    public async Task El_orden_por_clave_se_conserva_las_versiones_de_una_orden_van_a_la_misma_particion_en_el_mismo_orden()
    {
        Require();
        var (adapter, a, b) = ("TST-AAE-01", NewOrder(), NewOrder());
        await kafka.EnsureDeadLetterTopicAsync(adapter);
        await DeadLetterAsync(adapter, new Spec(a, 1, "ERP-ORD"));
        await DeadLetterAsync(adapter, new Spec(b, 1, "ERP-ORD"));
        await DeadLetterAsync(adapter, new Spec(a, 2, "ERP-ORD"));
        await DeadLetterAsync(adapter, new Spec(a, 3, "ERP-ORD"));

        var (code, _, _) = await RunAsync("--adaptador", adapter, "--ejecutar", "--orden", a, "--orden", b);

        code.Should().Be(0);
        var ofA = OriginOf(a);
        ofA.Select(r => KafkaEnvironment.Text(r.Message.Value)).Should().Equal(Body(a, 1, "ERP-ORD"), Body(a, 2, "ERP-ORD"), Body(a, 3, "ERP-ORD"));
        ofA.Select(r => r.Partition.Value).Distinct().Should().ContainSingle("la misma clave cae siempre en la misma partición");
        ofA.Select(r => r.Offset.Value).Should().BeInAscendingOrder();
        OriginOf(b).Should().ContainSingle();
    }

    [Fact]
    public async Task Los_veneno_y_lo_que_no_cumple_el_filtro_se_omiten_y_se_cuentan_por_motivo()
    {
        Require();
        var (adapter, order, other) = ("TST-AAF-01", NewOrder(), NewOrder());
        await kafka.EnsureDeadLetterTopicAsync(adapter);
        await DeadLetterAsync(adapter, new Spec(order, 1, "ERP-OK"));
        await DeadLetterAsync(adapter, new Spec(other, 1, "ERP-OTRA"));
        await kafka.ProduceAsync(KafkaEnvironment.DeadLetterTopic(adapter), new KafkaEnvironment.Record(Encoding.UTF8.GetBytes(order), "{esto no es json"u8.ToArray(), DeadLetterHeaders("x"), null));

        var (code, output, _) = await RunAsync("--adaptador", adapter, "--ejecutar", "--erp-codigo", "ERP-OK");

        code.Should().Be(0);
        OriginOf(order).Should().ContainSingle("el veneno no se repite");
        OriginOf(other).Should().BeEmpty();
        output.Should().Contain("leídos=3").And.Contain("Republicados=1").And.Contain("omitidos=2").And.Contain("cuerpo-ilegible=1").And.Contain("fuera-de-filtro=1");
    }

    [Fact]
    public async Task Los_filtros_por_posicion_y_por_hora_acotan_lo_que_se_repite()
    {
        Require();
        var (adapter, erp) = ("TST-AAG-01", "ERP-RANGO");
        await kafka.EnsureDeadLetterTopicAsync(adapter);
        var orders = Enumerable.Range(0, 4).Select(_ => NewOrder()).ToList();
        var offsets = new List<long>();
        // El bróker rechaza marcas de tiempo muy lejanas: las horas se cuentan hacia atrás desde ahora, dentro de la hora admitida.
        var now = DateTime.UtcNow;
        foreach (var (order, minutesAgo) in orders.Select((o, i) => (o, 40 - (i * 10))))
        {
            offsets.Add((await DeadLetterAsync(adapter, new Spec(order, 1, erp, now.AddMinutes(-minutesAgo)))).Offset.Value);
        }

        await RunAsync("--adaptador", adapter, "--ejecutar", "--desde-offset", offsets[1].ToString(), "--hasta-offset", offsets[2].ToString());
        orders.Select(o => OriginOf(o).Count).Should().Equal(new[] { 0, 1, 1, 0 }, "el rango de posiciones es inclusivo");

        await RunAsync("--adaptador", adapter, "--ejecutar", "--desde", now.AddMinutes(-25).ToString("O"), "--hasta", now.AddMinutes(-5).ToString("O"));
        orders.Select(o => OriginOf(o).Count).Should().Equal(new[] { 0, 1, 2, 1 }, "los de hace 20 y 10 minutos entran; los de hace 40 y 30 no");
    }

    [Fact]
    public async Task Un_topic_de_cola_de_errores_inexistente_es_un_fallo_de_lectura_y_no_publica()
    {
        Require();

        var (code, _, error) = await RunAsync("--adaptador", "TST-ZZZ-99", "--orden", "ORD-X");

        code.Should().BeOneOf(ExitCodes.Failure, ExitCodes.Connection);
        error.Should().Contain("Fallo de lectura");
    }
}
