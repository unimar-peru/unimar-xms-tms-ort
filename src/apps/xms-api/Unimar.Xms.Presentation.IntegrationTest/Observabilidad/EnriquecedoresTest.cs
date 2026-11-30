using System.Diagnostics;
using FluentAssertions;
using Serilog;
using Unimar.Xms.Presentation.IntegrationTest.Support;
using Unimar.Xms.Presentation.Observability;

namespace Unimar.Xms.Presentation.IntegrationTest.Observabilidad;

public sealed class EnriquecedoresTest
{
    private static (ILogger Logger, CapturingSink Sink) Build()
    {
        var sink = new CapturingSink();
        var logger = new LoggerConfiguration()
            .Enrich.With<AdapterCodeEnricher>()
            .Enrich.With<PiiSanitizerEnricher>()
            .WriteTo.Sink(sink)
            .CreateLogger();
        return (logger, sink);
    }

    [Fact]
    public void El_saneador_redacta_las_propiedades_sensibles_y_enmascara_correos_en_estructuras()
    {
        var (logger, sink) = Build();

        logger.Information(
            "Datos {Password} {@Persona} {Lista}",
            "p4ss",
            new { Nombre = "Ana", Correo = "ana@example.com", Token = "t0k" },
            new[] { "uno", "dos@example.org" });

        var texto = sink.Events.Single().RenderMessage();
        texto.Should().NotContain("p4ss").And.NotContain("ana@example.com").And.NotContain("t0k").And.NotContain("dos@example.org");
        texto.Should().Contain("Ana").And.Contain("uno");
    }

    [Fact]
    public void El_enriquecedor_de_adaptador_es_opcional_y_sin_codigo_no_añade_nada()
    {
        var (logger, sink) = Build();

        logger.Information("sin adaptador");

        sink.Events.Single().Properties.Should().NotContainKey(AdapterCodeEnricher.PropertyName);
    }

    [Fact]
    public void El_enriquecedor_de_adaptador_lee_el_codigo_del_baggage_de_la_actividad()
    {
        var (logger, sink) = Build();
        using var source = new ActivitySource("prueba.xms");
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "prueba.xms",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        using var activity = source.StartActivity("operacion");
        activity!.AddBaggage(AdapterCodeEnricher.TagName, "LGW-ORT-06");

        logger.Information("con adaptador");

        sink.Events.Single().Properties[AdapterCodeEnricher.PropertyName].ToString().Should().Be("\"LGW-ORT-06\"");
    }

    [Fact]
    public void El_enriquecedor_de_adaptador_ignora_un_codigo_invalido()
    {
        var (logger, sink) = Build();
        using var source = new ActivitySource("prueba.xms.invalido");
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "prueba.xms.invalido",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(listener);
        using var activity = source.StartActivity("operacion");
        activity!.SetTag(AdapterCodeEnricher.TagName, "lgw ort 6\nmalo");

        logger.Information("con codigo invalido");

        sink.Events.Single().Properties.Should().NotContainKey(AdapterCodeEnricher.PropertyName);
    }
}
