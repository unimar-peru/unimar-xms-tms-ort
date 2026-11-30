using FluentAssertions;
using Serilog;
using Serilog.Events;
using Unimar.Xms.Presentation.IntegrationTest.Support;
using Unimar.Xms.Presentation.Observability;

namespace Unimar.Xms.Presentation.IntegrationTest.Observabilidad;

/// <summary>ADR-0193 / S-34: el logger de arranque pasa por el saneador y un fallo de arranque no filtra secretos.</summary>
public sealed class StartupLoggingTest
{
    private const string Connection = "Server=db.interna,1433;Database=xms;User Id=sa;Password=Sup3rSecreta!;TrustServerCertificate=true";

    private static (ILogger Logger, CapturingSink Sink) Build()
    {
        var sink = new CapturingSink();
        return (StartupLogging.Configure().WriteTo.Sink(sink).CreateLogger(), sink);
    }

    [Fact]
    public void Un_error_de_arranque_con_una_cadena_de_conexion_no_deja_la_clave_ni_el_usuario_en_el_registro()
    {
        var (logger, sink) = Build();
        var fallo = new InvalidOperationException(
            $"No se pudo abrir la base: {Connection}",
            new InvalidOperationException("sasl.password=kafka-clave-1;sasl.username=svc-xms; token = abc123"));

        var relanzada = StartupLogging.ReportFailure(logger, fallo);

        relanzada.InnerException.Should().BeNull();
        relanzada.Message.Should().NotContain("Sup3rSecreta").And.NotContain("kafka-clave-1").And.NotContain("abc123")
            .And.Contain("System.InvalidOperationException").And.Contain("Database=xms");
        var evento = sink.Events.Single();
        evento.Level.Should().Be(LogEventLevel.Fatal);
        evento.Exception.Should().BeNull();
        var texto = evento.RenderMessage() + string.Join(' ', evento.Properties.Values.Select(v => v.ToString()));
        texto.Should().NotContain("Sup3rSecreta").And.NotContain("kafka-clave-1").And.NotContain("abc123").And.NotContain("User Id=sa");
        texto.Should().Contain("Server=db.interna,1433").And.Contain("Database=xms").And.Contain(StartupLogging.Redacted);
        texto.Should().Contain("System.InvalidOperationException");
    }

    [Theory]
    [InlineData("Password=abc;Server=x", "Password=[REDACTED];Server=x")]
    [InlineData("pwd = abc", "pwd=[REDACTED]")]
    [InlineData("falló con apikey=K-1\nsegunda línea", "falló con apikey=[REDACTED]\nsegunda línea")]
    [InlineData("conexión a kafka://usuario:clave@broker:9092/t", "conexión a kafka://[REDACTED]@broker:9092/t")]
    [InlineData("sin secretos: Server=x;Database=y", "sin secretos: Server=x;Database=y")]
    public void El_enmascarado_cubre_pares_de_nombre_secreto_y_credenciales_en_url(string entrada, string esperado) =>
        StartupLogging.MaskSecrets(entrada).Should().Be(esperado);

    [Fact]
    public void El_logger_de_arranque_enmascara_correos_y_propiedades_sensibles_como_el_definitivo()
    {
        var (logger, sink) = Build();

        logger.Error("Arranque {Password} {Contacto}", "p4ss", "ana@example.com");

        var texto = sink.Events.Single().RenderMessage();
        texto.Should().NotContain("p4ss").And.NotContain("ana@example.com");
    }
}
