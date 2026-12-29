using System.Diagnostics.Metrics;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Test.Support;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Application.Test.Orders;

/// <summary>
/// CA-XMS-022 y ADR-0096 §2.6: cada orden deja en el log una línea de negocio por movimiento, con la plantilla de SIL
/// («Movimiento · tipo · códigos · detalle»), en Information y escrita tras confirmar. El texto del tercero entra saneado; el rechazo de
/// XMS solo con código y campo.
/// </summary>
public sealed class OrderMovementLogTest
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private sealed class Harness
    {
        public Harness(DelegateGateway? gateway = null, IOrderHomologator? homologator = null)
        {
            var runtime = new AdapterRuntime(
                new AdapterRegistry(AdapterCatalog.Registrations),
                [new TestModule(Samples.Eco, Samples.Components(new ComponentOverrides { Gateway = gateway, Homologator = homologator }))],
                Samples.EmptyServices);
            var pipeline = new OrderPipeline(runtime, ProxiedSteps.Create(), []);
            Processor = OrderProcessors.Create(Store, new InMemoryShortTransaction(), (new RecordingPublisher(), pipeline, new FixedTime(Now), Log));
        }

        public InMemoryCorrelationStore Store { get; } = new();

        public MovementLogger Log { get; } = new();

        public OrderProcessor Processor { get; }
    }

    private static Task<IOrderOutcome> Reject(string message) =>
        Task.FromResult<IOrderOutcome>(new OrderRejected("lgw.ort06.business", "Rechazado", RejectionOrigin.Provider)
        {
            Errors = [new Error("lgw.ort06.business", message), new Error("lgw.ort06.business", "Segundo motivo")],
        });

    [Fact]
    public async Task Una_orden_aceptada_deja_recibida_y_aceptada_en_Information_con_los_codigos_de_la_orden()
    {
        var harness = new Harness();

        await harness.Processor.ProcessAsync(Samples.Request(), CancellationToken.None);

        var lines = harness.Log.Movements;
        lines.Should().HaveCount(2).And.OnlyContain(l => l.Level == LogLevel.Information);
        lines.Select(l => MovementLines.Parts(l).Kind).Should().Equal("Orden recibida de SIL", "Orden aceptada por eco de pruebas");
        lines[0].Template.Should().Be("Movimiento · {MovementKind:l} · {MovementCodes:l} · {MovementDetail:l}");
        MovementLines.Parts(lines[1]).Codes.Split(' ').Should().StartWith(["ERP-1", "ECO_TEST", "ORT-1"]).And.Contain("ORD-1");
    }

    [Theory]
    [InlineData("2026120009", "-")]
    [InlineData(null, "sin número de ORT")]
    public async Task La_linea_de_aceptada_lleva_el_numero_de_ORT_o_dice_que_falta(string? number, string expected)
    {
        var harness = new Harness(new DelegateGateway(_ => Task.FromResult<IOrderOutcome>(new OrderAccepted(number))));

        await harness.Processor.ProcessAsync(Samples.Request(), CancellationToken.None);

        var (_, codes, detail) = MovementLines.Parts(harness.Log.Movements[^1]);
        detail.Should().Be(expected);
        codes.Split(' ').Contains("2026120009").Should().Be(number is not null);
    }

    [Fact]
    public async Task Una_aceptacion_de_la_que_no_se_conoce_el_numero_avisa_y_se_cuenta()
    {
        var harness = new Harness(new DelegateGateway(_ => Task.FromResult<IOrderOutcome>(new OrderAccepted(null))));

        var counted = await CountMissingNumbersAsync(() => harness.Processor.ProcessAsync(Samples.Request(), CancellationToken.None));

        counted.Should().Be(1, "CA-XMS-016");
        harness.Log.Lines.Should().ContainSingle(l => l.Level == LogLevel.Warning).Which.Message.Should().Contain("sin número de ORT");
    }

    // No se sabe si LOGAWARE repite el número al actualizar con el mismo erpCodigo: si no lo repite, XMS ya lo conoce y no hay nada que avisar.
    [Fact]
    public async Task Un_reenvio_aceptado_sin_repetir_el_numero_ya_conocido_no_avisa_ni_se_cuenta()
    {
        var numbers = new Queue<string?>(["2026120009", null]);
        var harness = new Harness(new DelegateGateway(_ => Task.FromResult<IOrderOutcome>(new OrderAccepted(numbers.Dequeue()))));
        await harness.Processor.ProcessAsync(Samples.Request(version: 1), CancellationToken.None);

        var counted = await CountMissingNumbersAsync(() => harness.Processor.ProcessAsync(Samples.Request(version: 2), CancellationToken.None));

        counted.Should().Be(0);
        harness.Log.Lines.Should().NotContain(l => l.Level >= LogLevel.Warning);
        harness.Store.Rows.Should().ContainSingle().Which.OrtNumber.Should().Be("2026120009");
    }

    /// <summary>Dueño del contexto asíncrono que emite: el contador es compartido y otras pruebas pueden emitir a la vez.</summary>
    private static readonly AsyncLocal<object?> MeterOwner = new();

    private static async Task<long> CountMissingNumbersAsync(Func<Task> act)
    {
        long counted = 0;
        var owner = new object();
        MeterOwner.Value = owner;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Name == "xms.orders.accepted_without_number")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>(OnMeasurement);
#pragma warning disable S107 // La firma del callback de MeterListener tiene cuatro parámetros.
        void OnMeasurement(Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state)
        {
            if (ReferenceEquals(MeterOwner.Value, owner))
            {
                Interlocked.Add(ref counted, value);
            }
        }
#pragma warning restore S107
        listener.Start();
        await act();
        return Interlocked.Read(ref counted);
    }

    [Fact]
    public async Task Un_rechazo_del_tercero_lleva_su_texto_saneado_en_una_linea()
    {
        var gateway = new DelegateGateway(_ => Reject("El cliente juan.perez@correo.com\r\n con RUC 20100412447 no existe"));
        var harness = new Harness(gateway);

        await harness.Processor.ProcessAsync(Samples.Request(), CancellationToken.None);

        var (kind, _, detail) = MovementLines.Parts(harness.Log.Movements[^1]);
        kind.Should().Be("Orden rechazada por eco de pruebas");
        detail.Should().Be("lgw.ort06.business: El cliente ***@*** con RUC *** no existe | Segundo motivo");
    }

    [Fact]
    public async Task Un_rechazo_de_XMS_lleva_solo_el_codigo_y_el_campo_nunca_el_texto()
    {
        var homologator = new DelegateHomologator(_ => Result<OrderRequest>.Failure(
            new Error("catalog.missing", "Sin equivalencia para el cliente Juan Pérez.", "client")));
        var harness = new Harness(homologator: homologator);

        await harness.Processor.ProcessAsync(Samples.Request(), CancellationToken.None);

        var (kind, _, detail) = MovementLines.Parts(harness.Log.Movements[^1]);
        kind.Should().Be("Orden rechazada por XMS");
        detail.Should().Be("homologación: catalog.missing(client)");
    }

    [Fact]
    public async Task Un_fallo_tecnico_deja_la_linea_de_fallo_con_su_etapa_y_se_relanza()
    {
        var gateway = new DelegateGateway(_ => Task.FromException<IOrderOutcome>(new ProviderUnavailableException(Samples.Eco)));
        var harness = new Harness(gateway);

        var run = () => harness.Processor.ProcessAsync(Samples.Request(version: 2), CancellationToken.None);
        await run.Should().ThrowAsync<ProviderUnavailableException>();

        var (kind, _, detail) = MovementLines.Parts(harness.Log.Movements[^1]);
        kind.Should().Be("Orden con fallo técnico en XMS");
        detail.Should().Be("etapa call: ProviderUnavailableException");
    }

    [Fact]
    public async Task Una_version_igual_a_la_aplicada_deja_la_linea_de_descarte()
    {
        var harness = new Harness();
        await harness.Processor.ProcessAsync(Samples.Request(version: 2), CancellationToken.None);

        await harness.Processor.ProcessAsync(Samples.Request(version: 2), CancellationToken.None);

        var (kind, _, detail) = MovementLines.Parts(harness.Log.Movements[^1]);
        kind.Should().Be("Orden descartada en XMS");
        detail.Should().Be("versión ya aplicada");
    }

    [Theory]
    [InlineData("a@b.pe", "***@***")]
    [InlineData("línea\r\n\tpartida   en dos", "línea partida en dos")]
    [InlineData("pedido 1234567 y 12345678", "pedido 1234567 y ***")]
    [InlineData("   ", "-")]
    public void MovementText_sanea_correos_series_largas_de_digitos_y_saltos(string text, string expected) =>
        MovementText.Redact([text]).Should().Be(expected);

    // Casos: teléfonos y documentos con separadores, la serie tras muchos blancos y los controles.
    [Theory]
    [InlineData("Llamar al 987 654 321", "Llamar al ***")]
    [InlineData("Tel +51 987 654 321", "Tel ***")]
    [InlineData("Tel 987-654-321", "Tel ***")]
    [InlineData("Tel 987.654.321", "Tel ***")]
    [InlineData("Tel (01) 234-5678", "Tel ***")]
    [InlineData("DNI 4567890-1", "DNI ***")]
    [InlineData("a\0b\u001b[31mc", "ab[31mc")]
    [InlineData("cero\u200Bancho 2010\u200B0412447", "ceroancho ***")]
    [InlineData("el 2026-12-18 y el 18/12/2026, cita 2026-12-18 987 654 321", "el 2026-12-18 y el 18/12/2026, cita 2026-12-18 ***")]
    [InlineData("vence 21/12/2026", "vence 21/12/2026")]
    [InlineData("Tel 987\u2013654\u2013321", "Tel ***")]
    [InlineData("Tel 987\u2010654\u2010321", "Tel ***")]
    [InlineData("DNI 4567890\u22121", "DNI ***")]
    [InlineData("cita 2026-12-21 10:30, 2 contenedores de 40 pies", "cita 2026-12-21 10:30, 2 contenedores de 40 pies")]
    [InlineData("18/12/2026 4567890-1", "18/12/2026 ***")]
    [InlineData("RUC 20100412447, tel 987654321", "RUC ***, tel ***")]
    public void MovementText_enmascara_series_con_separadores_quita_controles_y_conserva_fechas(string text, string expected) =>
        MovementText.Redact([text]).Should().Be(expected);

    [Fact]
    public void MovementText_colapsa_los_blancos_antes_de_acotar_y_no_deja_un_trozo_de_serie()
    {
        MovementText.Redact([new string(' ', 995) + "20100412447"]).Should().Be("***");
        MovementText.Redact([new string('a', 995) + " 20100412447"]).Should().NotContain("201");
    }

    // Un texto que pasa del acotado de entrada: el corte no deja la mitad de una serie ni la parte local de un correo.
    [Theory]
    [InlineData("20100412447")]
    [InlineData("987 654 321")]
    [InlineData("juan.perez@empresa.pe")]
    public void MovementText_un_corte_del_texto_de_entrada_no_deja_un_trozo_de_serie_ni_de_correo(string tail)
    {
        for (var cut = 1; cut < tail.Length; cut++)
        {
            // Los blancos se colapsan: tras el corte, el trozo de la cola es lo único que queda del texto.
            var text = new string(' ', MovementText.MaxInputLength - cut) + tail;

            var redacted = MovementText.Redact([text]);

            redacted.Should().NotContainAny(["201", "987", "654", "juan", "perez"], $"el corte cae en el carácter {cut} de «{tail}»");
        }
    }

    // D-030: un plazo vencido no rompe el flujo (la línea se escribe tras confirmar) y tapa el texto entero; «sin coincidencia» sería una fuga.
    [Fact]
    public void MovementText_ante_un_plazo_vencido_no_lanza_y_tapa_el_texto_entero()
    {
        var hidden = MovementText.MaskOrHide("RUC 20100412447", _ => throw new RegexMatchTimeoutException("RUC 20100412447", "patrón", TimeSpan.FromSeconds(2)));

        hidden.Should().Be("***");
    }

    [Fact]
    public void MovementText_toma_hasta_cinco_textos_y_corta_en_300_caracteres()
    {
        MovementText.Redact(["1", "2", "3", "4", "5", "6"]).Should().Be("1 | 2 | 3 | 4 | 5");
        MovementText.Redact([new string('x', 400)]).Should().HaveLength(MovementText.MaxLength);
    }

    [Theory]
    [InlineData("OS-2026-000123", "OS-2026-000123")]
    [InlineData("con espacio", null)]
    [InlineData("a@b", null)]
    [InlineData(null, null)]
    public void Un_codigo_solo_se_escribe_si_es_un_codigo(string? text, string? expected) =>
        OrderMovement.Token(text).Should().Be(expected);
}
