using System.Diagnostics.Metrics;
using System.Diagnostics;
using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Orders;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// El adaptador completo contra el simulador (D-005): cada caso de LOGAWARE de los RF-XMS-003 a 011 con el estado que deja el
/// «tercero». Es la prueba de que lo que no cumple no llama, que reenviar no duplica y que cada falla se clasifica bien.
/// </summary>
public sealed class PipelineWithSimulatorTest
{
    /// <summary>Dueño del contexto asíncrono que emite: permite a un oyente de métricas contar solo lo de su prueba.</summary>
    private static readonly AsyncLocal<object?> MeterOwner = new();

    private static OrderAccepted Accepted(IOrderOutcome outcome) => outcome.Should().BeOfType<OrderAccepted>().Subject;

    private static OrderRejected Rejected(IOrderOutcome outcome) => outcome.Should().BeOfType<OrderRejected>().Subject;

    [Fact]
    public async Task Una_orden_valida_se_acepta_con_el_numero_de_ORT_y_el_tercero_la_recibe_una_sola_vez()
    {
        await using var harness = await Harness.StartAsync();

        var outcome = await harness.RunAsync(Samples.Sent(Samples.Data()));

        Accepted(outcome).OrtNumber.Should().Be("ORT0000001");
        harness.Simulator.State.Orders.Should().ContainSingle(o => o.ErpCodigo == "SIM-ACC-001" && o.Submissions == 1);
        harness.Simulator.State.Logins.Should().Be(1);
    }

    [Fact]
    public async Task Un_dato_obligatorio_vacio_no_llama_a_LOGAWARE_ni_inicia_sesion()
    {
        await using var harness = await Harness.StartAsync();

        var outcome = await harness.RunAsync(Samples.Sent(Samples.Mutate(d => d["contenedores"]![0]!["cantidad"] = 0)));

        Rejected(outcome).Code.Should().Be("ort06.cargo.quantity.invalid");
        harness.Simulator.State.Logins.Should().Be(0, "RNF-XMS-06: lo que no cumple se rechaza antes de llamar, sin gastar el límite de la API");
        harness.Simulator.State.Orders.Should().BeEmpty();
    }

    [Fact]
    public async Task Un_cliente_mapeado_a_un_RUC_con_digito_verificador_invalido_no_llama_a_ninguna_API()
    {
        await using var harness = await Harness.StartAsync();

        var outcome = await harness.RunAsync(Samples.Sent(Samples.Mutate(d => d["cliente"]!["codigo"] = "CLI-RUCMALO")));

        var rejected = Rejected(outcome);
        rejected.Code.Should().Be("ort06.customer.ruc.invalid");
        rejected.Origin.Should().Be(RejectionOrigin.XmsHomologation, "el RUC que viaja sale del mapeo de XMS: lo comprueba la homologación (D-061)");
        harness.Simulator.State.Logins.Should().Be(0);
    }

    [Fact]
    public async Task Un_cliente_sin_mapeo_vigente_no_llama_a_ninguna_API_y_nunca_viaja_el_RUC_de_SIL()
    {
        await using var harness = await Harness.StartAsync();

        var outcome = await harness.RunAsync(Samples.Sent(Samples.Mutate(d => d["cliente"]!["codigo"] = "CLI-BAJA")));

        var rejected = Rejected(outcome);
        rejected.Code.Should().Be("ort06.homologation.missing");
        rejected.Errors.Should().ContainSingle().Which.Field.Should().Be("cliente");
        harness.Simulator.State.Logins.Should().Be(0);
        harness.Simulator.State.Orders.Should().BeEmpty();
    }

    [Fact]
    public async Task Un_cliente_mapeado_a_un_RUC_que_no_existe_en_LOGAWARE_se_rechaza_por_CLI_01_sin_llamar_a_ORT_06()
    {
        await using var harness = await Harness.StartAsync();

        var outcome = await harness.RunAsync(Samples.Sent(Samples.Mutate(d => d["cliente"]!["codigo"] = "CLI-NOLGW")));

        var rejected = Rejected(outcome);
        rejected.Code.Should().Be("ort06.customer.not_found");
        rejected.Reason.Should().Contain("CLI-NOLGW").And.NotContain("20100000009", "el RUC de LOGAWARE no se cita (S-34)");
        harness.Simulator.State.Orders.Should().BeEmpty("no sale ninguna llamada a ORT-06 (CA-XMS-005)");
        harness.Simulator.State.Logins.Should().Be(1, "CLI-01 sí necesita sesión");
    }

    [Fact]
    public async Task Un_transportista_mapeado_que_no_existe_en_LOGAWARE_se_rechaza_por_PRO_01_sin_llamar_a_ORT_06()
    {
        await using var harness = await Harness.StartAsync();

        var outcome = await harness.RunAsync(Samples.Sent(Samples.Mutate(d => d["transportista"]!["codigo"] = "TRA-NOLGW")));

        var rejected = Rejected(outcome);
        rejected.Code.Should().Be("ort06.carrier.not_found");
        rejected.Origin.Should().Be(RejectionOrigin.Provider);
        rejected.Errors.Should().ContainSingle().Which.Field.Should().Be("transportista");
        rejected.Reason.Should().Contain("TRA-NOLGW").And.NotContain("20600000005", "el documento no se cita (S-34)");
        harness.Simulator.State.Orders.Should().BeEmpty("el mapeo no se da por bueno: no sale ninguna llamada a ORT-06");
        harness.Simulator.State.Arrivals.Should().Contain(a => a.Path == LogawareSimulatorApp.CarrierPath, "el transportista se comprueba en PRO-01");
    }

    [Fact]
    public async Task Un_cliente_y_un_transportista_inexistentes_en_LOGAWARE_se_rechazan_juntos()
    {
        await using var harness = await Harness.StartAsync();

        var outcome = await harness.RunAsync(Samples.Sent(Samples.Mutate(d =>
        {
            d["cliente"]!["codigo"] = "CLI-NOLGW";
            d["transportista"]!["codigo"] = "TRA-NOLGW";
        })));

        Rejected(outcome).Errors.Select(e => e.Code).Should().BeEquivalentTo("ort06.customer.not_found", "ort06.carrier.not_found");
    }

    [Fact]
    public async Task Sin_transportista_no_se_consulta_PRO_01_ni_viaja_el_transportista()
    {
        await using var harness = await Harness.StartAsync();

        Accepted(await harness.RunAsync(Samples.Sent(Samples.Mutate(d => d.Remove("transportista")))));

        harness.Simulator.State.Arrivals.Should().NotContain(a => a.Path == LogawareSimulatorApp.CarrierPath);
        harness.Simulator.State.LastBodyOf("SIM-ACC-001").Should().NotContain("transportistaDctoIdentidadNumero");
    }

    [Fact]
    public async Task Con_transportista_viajan_los_documentos_mapeados_y_no_los_RUC_de_SIL()
    {
        await using var harness = await Harness.StartAsync();

        Accepted(await harness.RunAsync(Samples.Sent(Samples.Mutate(d =>
        {
            d["cliente"]!["codigo"] = "CLI-000245";
            d["cliente"]!["ruc"] = "20512345678";
        }))));

        var header = JsonNode.Parse(harness.Simulator.State.LastBodyOf("SIM-ACC-001")!)!;
        header["clienteDctoIdentidadNumero"]!.GetValue<string>().Should().Be("20512345671", "el RUC de LOGAWARE de CLI-000245, no el de SIL");
        header["transportistaDctoIdentidadNumero"]!.GetValue<string>().Should().Be("20512345671", "el documento de LOGAWARE de TRA-0001");
        harness.Simulator.State.Arrivals.Should().Contain(a => a.Path == LogawareSimulatorApp.CarrierPath);
    }

    [Fact]
    public async Task Sin_equivalencia_la_orden_no_se_envia_y_el_rechazo_dice_cual_falta()
    {
        await using var harness = await Harness.StartAsync(new HarnessSettings { Catalog = Samples.Catalog().Without(Unimar.Xms.Application.Homologation.EquivalenceKind.CostCenter, "CALLAO") });

        var outcome = await harness.RunAsync(Samples.Sent(Samples.Data()));

        Rejected(outcome).Reason.Should().Contain("centro de costo").And.Contain("CALLAO");
        harness.Simulator.State.Logins.Should().Be(0);
    }

    [Fact]
    public async Task Reenviar_la_misma_clave_actualiza_la_orden_y_no_crea_otra()
    {
        await using var harness = await Harness.StartAsync();

        var first = Accepted(await harness.RunAsync(Samples.Sent(Samples.Data())));
        var second = Accepted(await harness.RunAsync(Samples.Sent(Samples.Mutate(d => d["contenedores"]![0]!["cantidad"] = 4))));

        second.OrtNumber.Should().Be(first.OrtNumber);
        harness.Simulator.State.Orders.Should().ContainSingle(o => o.Submissions == 2, "CA-XMS-009 y 014: una sola orden con el mismo erpCodigo");
    }

    [Fact]
    public async Task Un_reintento_del_mismo_mensaje_no_duplica_la_orden_en_LOGAWARE()
    {
        await using var harness = await Harness.StartAsync();
        var request = Samples.Sent(Samples.Data());

        await harness.RunAsync(request);
        await harness.RunAsync(request);
        await harness.RunAsync(request);

        harness.Simulator.State.Orders.Should().ContainSingle();
    }

    [Fact]
    public async Task La_anulacion_C_llega_a_la_misma_orden_y_la_anula()
    {
        await using var harness = await Harness.StartAsync();
        var created = Accepted(await harness.RunAsync(Samples.Sent(Samples.Data())));
        var cancel = Samples.Sent(new JsonObject { ["cliente"] = new JsonObject { ["ruc"] = "20100412447" }, ["motivoAnulacion"] = "cliente cancela" }, OrderAction.Cancel);

        var outcome = await harness.RunAsync(cancel);

        Accepted(outcome).OrtNumber.Should().Be(created.OrtNumber);
        harness.Simulator.State.Find("SIM-ACC-001")!.Cancelled.Should().BeTrue();
    }

    [Fact]
    public async Task La_anulacion_C_lleva_el_documento_mapeado_del_cliente_y_no_el_RUC_de_SIL()
    {
        await using var harness = await Harness.StartAsync();
        var customer = new JsonObject { ["codigo"] = "CLI-000245", ["ruc"] = "20512345678" };
        Accepted(await harness.RunAsync(Samples.Sent(Samples.Mutate(d => d["cliente"] = customer.DeepClone()))));

        Accepted(await harness.RunAsync(Samples.Sent(new JsonObject { ["cliente"] = customer.DeepClone() }, OrderAction.Cancel)));

        var header = JsonNode.Parse(harness.Simulator.State.LastBodyOf("SIM-ACC-001")!)!;
        header["evento"]!.GetValue<string>().Should().Be("C");
        header["clienteDctoIdentidadNumero"]!.GetValue<string>().Should().Be("20512345671", "D-061: la anulación usa el documento mapeado");
    }

    [Fact]
    public async Task La_anulacion_de_un_cliente_sin_mapeo_se_rechaza_sin_llamar_a_LOGAWARE()
    {
        await using var harness = await Harness.StartAsync();

        var outcome = await harness.RunAsync(Samples.Sent(new JsonObject { ["cliente"] = new JsonObject { ["codigo"] = "CLI-DESCONOCIDO", ["ruc"] = "20100412447" } }, OrderAction.Cancel));

        Rejected(outcome).Code.Should().Be("ort06.homologation.missing");
        harness.Simulator.State.Logins.Should().Be(0);
    }

    [Fact]
    public async Task La_anulacion_de_una_orden_que_LOGAWARE_no_conoce_es_un_rechazo_de_negocio()
    {
        await using var harness = await Harness.StartAsync();
        var cancel = Samples.Sent(new JsonObject { ["cliente"] = new JsonObject { ["ruc"] = "20100412447" } }, OrderAction.Cancel);

        var outcome = await harness.RunAsync(cancel);

        Rejected(outcome).Reason.Should().Contain("no existe");
    }

    [Fact]
    public async Task Un_rechazo_de_negocio_de_LOGAWARE_vuelve_con_sus_errores_y_no_se_reintenta()
    {
        await using var harness = await Harness.StartAsync();

        var outcome = await harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-REJECT-1"));

        var rejected = Rejected(outcome);
        rejected.Code.Should().Be("lgw.rejected");
        rejected.Reason.Should().Contain("rechazo de negocio simulado");
        rejected.Origin.Should().Be(RejectionOrigin.Provider);
        rejected.Errors.Should().ContainSingle().Which.Should().Match<Error>(e => e.Code == "lgw.rejected" && e.Message.Contains("rechazo de negocio simulado"));
    }

    [Fact]
    public async Task Una_validacion_o_una_homologacion_fallida_declara_su_origen()
    {
        await using var harness = await Harness.StartAsync(new HarnessSettings { Catalog = Samples.Catalog().Without(Unimar.Xms.Application.Homologation.EquivalenceKind.CostCenter, "CALLAO") });

        var validation = Rejected(await harness.RunAsync(Samples.Sent(Samples.Mutate(d => d["contenedores"]![0]!["cantidad"] = 0))));
        var homologation = Rejected(await harness.RunAsync(Samples.Sent(Samples.Data())));

        validation.Origin.Should().Be(RejectionOrigin.XmsValidation);
        homologation.Origin.Should().Be(RejectionOrigin.XmsHomologation);
        homologation.Errors.Should().ContainSingle().Which.Field.Should().Be("centroCosto");
    }

    [Fact]
    public async Task Un_cambio_o_una_anulacion_sobre_una_orden_ya_planificada_se_rechaza_con_su_codigo_y_sin_reintento()
    {
        await using var harness = await Harness.StartAsync();
        Accepted(await harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-PLANNED-1")));

        var change = await harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-PLANNED-1"));
        var cancel = await harness.RunAsync(Samples.Sent(new JsonObject { ["cliente"] = new JsonObject { ["ruc"] = "20100412447" } }, OrderAction.Cancel, erp: "SIM-PLANNED-1"));

        Rejected(change).Code.Should().Be("lgw.ort06.already_planned");
        Rejected(cancel).Code.Should().Be("lgw.ort06.already_planned");
        harness.Simulator.State.Find("SIM-PLANNED-1")!.Cancelled.Should().BeFalse();
    }

    [Fact]
    public async Task Una_falla_5xx_es_indisponibilidad_de_infraestructura()
    {
        await using var harness = await Harness.StartAsync();

        var act = () => harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-500-1"));

        var error = (await act.Should().ThrowAsync<ProviderUnavailableException>()).Which;
        error.Adapter.ToString().Should().Be("LGW-ORT-06");
        error.InnerException.Should().BeOfType<LogawareUnavailableException>();
    }

    [Fact]
    public async Task Una_caida_sostenida_abre_el_circuito_aunque_la_verificacion_salga_de_la_cache_y_la_proporcion_supere_el_cincuenta_por_ciento()
    {
        // ADR-0056 D4: umbral por encima de 0,5. El breaker mide llamadas HTTP reales: sesión (1) y CLI-01 (1) sanas, luego
        // ORT-06 caída. Contar pasos de la tubería deja la verificación en caché como un éxito por orden y la proporción en 50 %.
        await using var harness = await Harness.StartAsync(new HarnessSettings
        {
            RealBreaker = new CircuitBreakerSettings { FailureRatio = 0.6, MinimumThroughput = 5 },
        });
        var request = Samples.Sent(Samples.Data(), erp: "SIM-500-1");

        var opened = false;
        var unavailable = 0;
        for (var attempt = 0; attempt < 12 && !opened; attempt++)
        {
            try
            {
                await harness.RunAsync(request);
            }
            catch (CircuitOpenException)
            {
                opened = true;
            }
            catch (ProviderUnavailableException)
            {
                unavailable++;
            }
        }

        unavailable.Should().BeGreaterThan(0, "los primeros intentos fallan antes de que el circuito se abra");
        opened.Should().BeTrue("la caída sostenida de LOGAWARE debe abrir el circuito con una proporción de 0,6");
    }

    [Fact]
    public async Task Una_falla_tecnica_que_se_recupera_acepta_en_el_siguiente_intento_con_la_misma_clave()
    {
        await using var harness = await Harness.StartAsync();
        var request = Samples.Sent(Samples.Data(), erp: "SIM-500ONCE-1");

        await FluentActions.Awaiting(() => harness.RunAsync(request)).Should().ThrowAsync<ProviderUnavailableException>();
        var outcome = await harness.RunAsync(request);

        Accepted(outcome).OrtNumber.Should().NotBeNullOrEmpty();
        harness.Simulator.State.Orders.Should().ContainSingle(o => o.Submissions == 1);
    }

    [Fact]
    public async Task Una_respuesta_que_no_es_JSON_queda_sin_clasificar_para_reintentar_en_sitio()
    {
        await using var harness = await Harness.StartAsync();

        var act = () => harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-GARBAGE-1"));

        await act.Should().ThrowAsync<LogawareProtocolException>();
    }

    [Fact]
    public async Task Un_tiempo_agotado_es_indisponibilidad()
    {
        await using var harness = await Harness.StartAsync(new HarnessSettings { CallTimeout = TimeSpan.FromMilliseconds(300) });

        var act = () => harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-TIMEOUT-1"));

        await act.Should().ThrowAsync<ProviderUnavailableException>();
    }

    [Fact]
    public async Task Con_el_tercero_lento_la_orden_vence_por_su_tope_total_como_indisponibilidad_sin_esperar_el_plazo_de_la_llamada()
    {
        // El reloj del banco es manual pero sus temporizadores son reales: el tope de 300 ms corre en tiempo real, muy por debajo del plazo
        // de la llamada (30 s) y de la demora del simulador (10 s).
        await using var harness = await Harness.StartAsync(new HarnessSettings { CallTimeout = TimeSpan.FromSeconds(30), OrderTimeout = TimeSpan.FromMilliseconds(300) });
        var started = Stopwatch.GetTimestamp();

        var act = () => harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-TIMEOUT-1"));

        var thrown = (await act.Should().ThrowAsync<ProviderUnavailableException>()).Which;
        thrown.InnerException.Should().BeAssignableTo<OperationCanceledException>("lo cortó el tope de la orden, no el plazo de la llamada ni un fallo del tercero");
        thrown.Adapter.ToString().Should().Be("LGW-ORT-06");
        Stopwatch.GetElapsedTime(started).Should().BeLessThan(TimeSpan.FromSeconds(8), "el tope corta la llamada en vuelo; no espera los 10 s del simulador ni los 30 s del plazo");
    }

    [Fact]
    public async Task Una_respuesta_tardia_pero_dentro_del_plazo_se_acepta()
    {
        await using var harness = await Harness.StartAsync();

        Accepted(await harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-LATE-1"))).OrtNumber.Should().NotBeNull();
    }

    [Fact]
    public async Task Una_aceptacion_sin_numero_de_ORT_se_publica_igual_y_se_cuenta()
    {
        await using var harness = await Harness.StartAsync();
        var alerts = 0;
        // El contador es compartido: otra prueba del proyecto también corre SIM-NONUM-1 en paralelo. El oyente se invoca de
        // forma síncrona en el flujo del emisor, así que solo cuenta lo emitido desde el contexto de ESTA prueba.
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
#pragma warning disable S107 // La forma de MeasurementCallback<T> la impone la BCL: 4 parámetros.
        void OnMeasurement(Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state)
        {
            if (ReferenceEquals(MeterOwner.Value, owner))
            {
                Interlocked.Add(ref alerts, (int)value);
            }
        }
#pragma warning restore S107
        listener.Start();

        var outcome = await harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-NONUM-1"));

        Accepted(outcome).OrtNumber.Should().BeNull();
        alerts.Should().Be(1, "CA-XMS-016: se registra en el contador");
        harness.Logs.Lines.Should().Contain(line => line.Contains("Information") && line.Contains("sin número de ORT"), "es la respuesta documentada del Swagger, no una anomalía");
        harness.Logs.Lines.Should().NotContain(line => line.Contains("Warning") && line.Contains("sin número de ORT"));
    }

    [Fact]
    public async Task Una_aceptacion_isSuccess_sin_numero_publica_ORT_nula()
    {
        await using var harness = await Harness.StartAsync(new HarnessSettings { Simulator = o => o.OrtNumberInReply = false });

        var outcome = await harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-ACC-001"));

        Accepted(outcome).OrtNumber.Should().BeNull("el Swagger documenta la aceptación de ORT-06 como {\"isSuccess\": true}, sin número");
        harness.Simulator.State.Find("SIM-ACC-001").Should().NotBeNull("LOGAWARE sí creó la orden");
    }

    [Fact]
    public async Task Con_el_token_vencido_en_el_servidor_XMS_se_autentica_de_nuevo_y_la_orden_se_envia_sin_que_nadie_lo_note()
    {
        await using var harness = await Harness.StartAsync();
        Accepted(await harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-ACC-001")));
        using var http = new HttpClient { BaseAddress = new Uri(harness.Simulator.BaseUrl) };
        await http.PostAsync("/sim/expire-tokens", null, TestContext.Current.CancellationToken);

        var outcome = await harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-ACC-002"));

        Accepted(outcome).OrtNumber.Should().NotBeNull();
        harness.Simulator.State.Logins.Should().Be(2, "CA-XMS-011 y 013: una sola re-autenticación");
        harness.Simulator.State.Orders.Should().HaveCount(2);
    }

    [Fact]
    public async Task Con_el_reloj_comprimido_la_sesion_se_renueva_antes_de_vencer_a_los_15_minutos()
    {
        await using var harness = await Harness.StartAsync();
        await harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-ACC-001"));

        harness.Time.Advance(TimeSpan.FromMinutes(16));
        var outcome = await harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-ACC-002"));

        Accepted(outcome).Should().NotBeNull();
        harness.Simulator.State.Logins.Should().Be(2, "renovación proactiva: el token del servidor aún valía 4 minutos");
    }

    [Fact]
    public async Task Si_el_token_vence_antes_de_la_renovacion_proactiva_la_recuperacion_reactiva_lo_cubre()
    {
        await using var harness = await Harness.StartAsync(new HarnessSettings { Simulator = s => s.TokenLifetime = TimeSpan.FromMinutes(5) });
        await harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-ACC-001"));

        harness.Time.Advance(TimeSpan.FromMinutes(6));
        var outcome = await harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-ACC-002"));

        Accepted(outcome).Should().NotBeNull();
        harness.Simulator.State.Logins.Should().Be(2);
    }

    [Fact]
    public async Task Varias_ordenes_a_la_vez_con_la_sesion_por_renovar_hacen_un_solo_inicio_de_sesion()
    {
        await using var harness = await Harness.StartAsync();

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => harness.RunAsync(Samples.Sent(Samples.Data(), erp: $"SIM-ACC-{i:000}"))));

        outcomes.Should().OnlyContain(o => o is OrderAccepted);
        harness.Simulator.State.Logins.Should().Be(1, "CA-XMS-012");
        harness.Simulator.State.Orders.Should().HaveCount(10);
    }

    [Fact]
    public async Task El_enlace_con_la_orden_es_el_erpCodigo_y_el_numero_de_ORT_y_nunca_el_transactionId()
    {
        await using var harness = await Harness.StartAsync();

        var outcome = Accepted(await harness.RunAsync(Samples.Sent(Samples.Data())));

        harness.Simulator.State.Find("SIM-ACC-001")!.Number.Should().Be(outcome.OrtNumber);
        harness.Simulator.State.Orders.Should().NotContain(o => o.ErpCodigo == Samples.Tx.Value, "CA-XMS-025");
    }

    [Fact]
    public async Task La_traza_lleva_el_adaptador_y_las_llamadas_internas_LO_01_y_CLI_01_filtrables_por_prefijo()
    {
        // Otras pruebas del proyecto, en paralelo, emiten al mismo ActivitySource: se filtra por la traza de esta prueba.
        using var testSource = new ActivitySource("prueba.xms.lgw.ort06.traza");
        var activities = new List<Activity>();
        var traceId = default(ActivityTraceId);
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == XmsTelemetry.SourceName || source == testSource,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = a =>
            {
                if (a.TraceId == traceId)
                {
                    lock (activities)
                    {
                        activities.Add(a);
                    }
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        using var root = testSource.StartActivity("prueba");
        traceId = root!.TraceId;
        await using var harness = await Harness.StartAsync();

        await harness.RunAsync(Samples.Sent(Samples.Data()));

        List<Activity> seen;
        lock (activities)
        {
            seen = [.. activities];
        }

        var codes = seen.Where(a => a.OperationName == "xms.provider.call").Select(a => (string?)a.GetTagItem("unimar.adapter.code")).ToList();
        codes.Should().Contain(["LGW-LO-01", "LGW-CLI-01", "LGW-PRO-01", "LGW-ORT-06"]);
        seen.Where(a => a.OperationName == "xms.provider.call").Should().OnlyContain(a => (string?)a.GetTagItem("unimar.adapter.system") == "LGW");
        seen.Where(a => a.OperationName == "xms.provider.call").Should().OnlyContain(a => (string?)a.GetTagItem("xms.call.parent") == "LGW-ORT-06");
        var steps = seen.Where(a => a.OperationName == "xms.pipeline.step").Select(a => (string?)a.GetTagItem("xms.pipeline.step")).ToList();
        steps.Should().Equal("validate", "homologate", "precheck", "translate", "call");
        seen.Where(a => a.OperationName == "xms.pipeline.step").Should().OnlyContain(a => (string?)a.GetTagItem("unimar.adapter.code") == "LGW-ORT-06");
    }

    [Fact]
    public async Task Un_fallo_deja_la_etapa_en_la_excepcion_para_la_unica_linea_de_error_del_borde()
    {
        await using var harness = await Harness.StartAsync();

        var act = () => harness.RunAsync(Samples.Sent(Samples.Data(), erp: "SIM-500-1"));

        var error = (await act.Should().ThrowAsync<ProviderUnavailableException>()).Which;
        error.Data[AdapterAttributes.Stage].Should().Be("call");
    }

    [Fact]
    public async Task Ni_el_token_ni_las_credenciales_aparecen_en_los_registros_ni_en_los_mensajes_de_error()
    {
        await using var harness = await Harness.StartAsync();
        var token = (await harness.Components.Session.AcquireAsync(TestContext.Current.CancellationToken)).Token!;
        var messages = new List<string>();
        foreach (var erp in new[] { "SIM-ACC-001", "SIM-REJECT-1", "SIM-500-1", "SIM-GARBAGE-1", "SIM-NONUM-1" })
        {
            try
            {
                var outcome = await harness.RunAsync(Samples.Sent(Samples.Data(), erp: erp));
                messages.Add(outcome.ToString() ?? string.Empty);
            }
            catch (Exception error)
            {
                messages.Add(error.ToString());
            }
        }

        var everything = string.Join('\n', harness.Logs.Lines.Concat(messages));
        everything.Should().NotContain(token, "S-43: el token nunca llega a un registro");
        everything.Should().NotContain("simulador", "S-43: las credenciales tampoco");
        everything.Should().NotContain("Bearer");
    }
}
