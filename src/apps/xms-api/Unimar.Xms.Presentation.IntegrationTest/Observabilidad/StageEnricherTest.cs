using FluentAssertions;
using Serilog;
using Serilog.Events;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Presentation.IntegrationTest.Support;
using Unimar.Xms.Presentation.Observability;

namespace Unimar.Xms.Presentation.IntegrationTest.Observabilidad;

/// <summary>CA-XMS-024: la línea de error lleva la etapa donde ocurrió y su causa probable, sin mensajes ni datos de la orden.</summary>
public sealed class StageEnricherTest
{
    private static readonly AdapterCode Adapter = AdapterCode.Parse("LGW-ORT-06");

    private static (ILogger Logger, CapturingSink Sink) Build()
    {
        var sink = new CapturingSink();
        return (new LoggerConfiguration().Enrich.With<StageEnricher>().WriteTo.Sink(sink).CreateLogger(), sink);
    }

    private static Exception Marked(Exception error, string stage)
    {
        error.Data[AdapterAttributes.Stage] = stage;
        return error;
    }

    [Fact]
    public void Un_error_con_etapa_lleva_la_etapa_y_la_causa_probable()
    {
        var (logger, sink) = Build();

        logger.Error(Marked(new ProviderUnavailableException(Adapter), "call"), "falló");

        var properties = sink.Events.Single().Properties;
        ((ScalarValue)properties["stage"]).Value.Should().Be("call");
        ((ScalarValue)properties["probableCause"]).Value.Should().Be("tercero-no-disponible");
    }

    [Theory]
    [InlineData("circuito-abierto")]
    [InlineData("orden-permanente")]
    [InlineData("InvalidOperationException")]
    public void La_causa_probable_distingue_circuito_orden_permanente_y_el_resto(string cause)
    {
        var (logger, sink) = Build();
        Exception error = cause switch
        {
            "circuito-abierto" => new CircuitOpenException(Adapter.Value),
            "orden-permanente" => new PermanentOrderException("x"),
            _ => new InvalidOperationException("x"),
        };

        logger.Error(Marked(error, "precheck"), "falló");

        ((ScalarValue)sink.Events.Single().Properties["probableCause"]).Value.Should().Be(cause);
    }

    [Fact]
    public void La_etapa_se_encuentra_aunque_este_en_una_excepcion_interna()
    {
        var (logger, sink) = Build();

        logger.Error(new InvalidOperationException("externa", Marked(new TimeoutException("interna"), "translate")), "falló");

        ((ScalarValue)sink.Events.Single().Properties["stage"]).Value.Should().Be("translate");
    }

    [Fact]
    public void Sin_excepcion_o_sin_etapa_no_añade_nada()
    {
        var (logger, sink) = Build();

        logger.Information("sin error");
        logger.Error(new InvalidOperationException("sin etapa"), "falló");

        sink.Events.Should().OnlyContain(e => !e.Properties.ContainsKey("stage") && !e.Properties.ContainsKey("probableCause"));
    }

    [Fact]
    public void El_mensaje_de_la_excepcion_no_viaja_como_causa()
    {
        var (logger, sink) = Build();

        logger.Error(Marked(new InvalidOperationException("dato personal ana@example.com"), "call"), "falló");

        ((ScalarValue)sink.Events.Single().Properties["probableCause"]).Value!.ToString().Should().NotContain("ana@example.com");
    }
}
