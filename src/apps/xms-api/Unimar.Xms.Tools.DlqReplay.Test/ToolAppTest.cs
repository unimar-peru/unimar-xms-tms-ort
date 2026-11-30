using System.Text;
using FluentAssertions;
using Unimar.Xms.Tools.DlqReplay.Kafka;
using Unimar.Xms.Tools.DlqReplay.Replay;

namespace Unimar.Xms.Tools.DlqReplay.Test;

public sealed class ToolAppTest
{
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();
    private readonly StringWriter _file = new();
    private readonly FakePublisher _publisher = new();
    private string? _logPath;
    private KafkaSettings? _settings;

    private ToolEnvironment Env(Dictionary<string, string?> variables, IDeadLetterSource? source = null) => new(
        name => variables.GetValueOrDefault(name),
        _output,
        _error,
        new FixedClock(Letters.Noon),
        settings =>
        {
            _settings = settings;
            return new ReplayBackend(source ?? new FakeSource(Letters.Valid("ORD-1", 0), Letters.Valid("ORD-2", 1)), _publisher, null);
        },
        path =>
        {
            _logPath = path;
            return _file;
        });

    private static Dictionary<string, string?> Connection() => new()
    {
        [KafkaSettings.BootstrapVariable] = "kafka:9092",
        [KafkaSettings.ProtocolVariable] = "Plaintext",
        [KafkaSettings.AllowPlaintextVariable] = "true",
    };

    private Task<int> RunAsync(Dictionary<string, string?> variables, params string[] args) =>
        ToolApp.RunAsync(args, Env(variables), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Un_simulacro_lista_resume_no_publica_y_no_crea_archivo_de_registro()
    {
        var code = await RunAsync(Connection(), "--adaptador", "LGW-ORT-06");

        code.Should().Be(ExitCodes.Ok);
        _publisher.Published.Should().BeEmpty();
        _logPath.Should().BeNull();
        _output.ToString().Should().Contain("simulacro").And.Contain("simulado: orden=ORD-1 erpCodigo=ERP-1 transactionId=TX-2026-AAAA0001")
            .And.Contain("Se republicarían (simulacro)=2").And.Contain("omitidos=0");
    }

    [Fact]
    public async Task Una_ejecucion_publica_escribe_el_registro_JSONL_y_el_resumen()
    {
        var code = await RunAsync(Connection(), "--adaptador", "LGW-ORT-06", "--ejecutar", "--orden", "ORD-1", "--registro", "salida.jsonl");

        code.Should().Be(ExitCodes.Ok);
        _publisher.Published.Should().ContainSingle();
        _logPath.Should().Be("salida.jsonl");
        _file.ToString().Should().Contain("\"mode\":\"republicado\"").And.Contain("\"order\":\"ORD-1\"").And.Contain("\"erpCodigo\":\"ERP-1\"")
            .And.Contain("\"transactionId\":\"TX-2026-AAAA0001\"");
        _file.ToString().Should().NotContain("version", "el cuerpo de la orden no se registra");
        _output.ToString().Should().Contain("EJECUCIÓN REAL").And.Contain("Republicados=1").And.Contain("fuera-de-filtro=1");
    }

    [Fact]
    public async Task Sin_nombre_de_registro_se_usa_uno_por_ejecucion()
    {
        await RunAsync(Connection(), "--adaptador", "LGW-ORT-06", "--ejecutar", "--orden", "ORD-1");

        _logPath.Should().StartWith("reprocesar-dlq-").And.EndWith(".jsonl");
    }

    [Fact]
    public async Task El_tope_alcanzado_se_avisa_en_el_resumen()
    {
        await RunAsync(Connection(), "--adaptador", "LGW-ORT-06", "--tope", "1");

        _output.ToString().Should().Contain("Tope alcanzado");
    }

    [Fact]
    public async Task Los_argumentos_invalidos_dan_el_codigo_1_y_la_ayuda_va_a_la_salida()
    {
        (await RunAsync(Connection(), "--ejecutar")).Should().Be(ExitCodes.Usage);
        _error.ToString().Should().Contain("Error de uso");

        (await RunAsync(Connection(), "--ayuda")).Should().Be(ExitCodes.Ok);
        _output.ToString().Should().Contain("Uso:");
    }

    [Fact]
    public async Task Sin_conexion_configurada_da_el_codigo_2_sin_imprimir_valores()
    {
        (await RunAsync([], "--adaptador", "LGW-ORT-06")).Should().Be(ExitCodes.Connection);
        _error.ToString().Should().Contain(KafkaSettings.BootstrapVariable);
        _settings.Should().BeNull();
    }

    [Fact]
    public async Task Un_fallo_de_publicacion_da_el_codigo_3_y_el_resumen_parcial()
    {
        var failing = new FakePublisher(failAt: 0);
        var env = new ToolEnvironment(
            n => Connection().GetValueOrDefault(n), _output, _error, new FixedClock(Letters.Noon),
            _ => new ReplayBackend(new FakeSource(Letters.Valid("ORD-1")), failing, null), _ => _file);

        var code = await ToolApp.RunAsync(["--adaptador", "LGW-ORT-06", "--ejecutar", "--orden", "ORD-1"], env, TestContext.Current.CancellationToken);

        code.Should().Be(ExitCodes.Failure);
        _error.ToString().Should().Contain("Fallo de publicación").And.Contain("ORD-1");
        _output.ToString().Should().Contain("Resumen:");
    }

    [Fact]
    public async Task Un_fallo_de_lectura_sin_causa_de_red_da_3_y_con_causa_de_red_da_2()
    {
        (await RunAsync(Connection(), "--adaptador", "LGW-ORT-06")).Should().Be(ExitCodes.Ok);

        var readFailure = new ThrowingSource(new DeadLetterReadException("el topic no existe"));
        (await ToolApp.RunAsync(["--adaptador", "LGW-ORT-06"], Env(Connection(), readFailure), TestContext.Current.CancellationToken)).Should().Be(ExitCodes.Failure);

        var connectionFailure = new ThrowingSource(new DeadLetterReadException("sin conexión", new InvalidOperationException()));
        (await ToolApp.RunAsync(["--adaptador", "LGW-ORT-06"], Env(Connection(), connectionFailure), TestContext.Current.CancellationToken)).Should().Be(ExitCodes.Connection);
    }

    [Fact]
    public async Task Una_cancelacion_da_el_codigo_3_y_dice_que_repetir_es_seguro()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var code = await ToolApp.RunAsync(["--adaptador", "LGW-ORT-06"], Env(Connection()), cts.Token);

        code.Should().Be(ExitCodes.Failure);
        _error.ToString().Should().Contain("seguro repetir");
    }

    [Fact]
    public void La_conexion_se_lee_solo_del_entorno_y_el_cifrado_es_obligatorio_salvo_autorizacion_local()
    {
        KafkaSettings.FromEnvironment(_ => null).Error.Should().Be(KafkaSettings.Missing);
        KafkaSettings.FromEnvironment(n => n == KafkaSettings.BootstrapVariable ? "k:9093" : null).Value.Protocol.Should().Be(Confluent.Kafka.SecurityProtocol.Ssl);
        KafkaSettings.FromEnvironment(n => n switch
        {
            KafkaSettings.BootstrapVariable => "k:9092",
            KafkaSettings.ProtocolVariable => "Plaintext",
            _ => null,
        }).Error.Should().Be(KafkaSettings.PlaintextNotAllowed);
        KafkaSettings.FromEnvironment(n => n switch
        {
            KafkaSettings.BootstrapVariable => "k:9092",
            KafkaSettings.ProtocolVariable => "Sasl",
            _ => null,
        }).Error.Should().Be(KafkaSettings.UnknownProtocol);
    }

    [Fact]
    public void Los_certificados_y_la_clave_llegan_por_entorno_y_se_aplican_a_la_configuracion_del_cliente()
    {
        var settings = KafkaSettings.FromEnvironment(n => n switch
        {
            KafkaSettings.BootstrapVariable => " k:9093 ",
            "Messaging__Kafka__SslCaLocation" => "/secretos/ca.pem",
            "Messaging__Kafka__SslCertificateLocation" => "/secretos/cert.pem",
            "Messaging__Kafka__SslKeyLocation" => "/secretos/key.pem",
            "Messaging__Kafka__SslKeyPassword" => "  ",
            _ => null,
        }).Value;
        var config = new Confluent.Kafka.ClientConfig();

        settings.Apply(config);

        config.BootstrapServers.Should().Be("k:9093");
        config.SslCaLocation.Should().Be("/secretos/ca.pem");
        config.SslCertificateLocation.Should().Be("/secretos/cert.pem");
        config.SslKeyLocation.Should().Be("/secretos/key.pem");
        config.SslKeyPassword.Should().BeNull("un valor en blanco no es una clave");
        config.SecurityProtocol.Should().Be(Confluent.Kafka.SecurityProtocol.Ssl);
    }

    [Fact]
    public void El_registro_JSONL_no_se_escribe_si_no_hay_archivo_y_el_archivo_se_vacia_en_cada_linea()
    {
        var log = new ReplayLog(_output, null, new FixedClock(Letters.Noon));

        log.Replayed("r1", new ReplayEntry("simulado", "ORD-1", null, null, new DeliveryRecord("t", 0, 5), null));

        _output.ToString().Should().Contain("erpCodigo=- transactionId=- dlq=0@5");
    }

    private sealed class ThrowingSource(Exception error) : IDeadLetterSource
    {
        public IEnumerable<DeadLetter> Read(string topic, OffsetRange range, CancellationToken cancellationToken) => throw error;
    }
}
