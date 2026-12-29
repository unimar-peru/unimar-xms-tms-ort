using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Serilog.Events;
using Unimar.Xms.Presentation.IntegrationTest.Support;
using Unimar.Xms.Presentation.Observability;

namespace Unimar.Xms.Presentation.IntegrationTest.Observabilidad;

/// <summary>
/// Nivel de la línea de acceso (una por petición): las sondas de salud correctas van en Debug, como en el gateway de la suite, para no
/// tapar el tráfico funcional; si fallan, o cualquier otra ruta, conservan el nivel por defecto de Serilog.
/// </summary>
[Collection(RegistroDePeticionesCollection.Name)]
public sealed class LineaDeAccesoTest
{
    private readonly XmsApiFactory _factory;

    public LineaDeAccesoTest(XmsApiFactory factory)
    {
        _factory = factory;
        _factory.Sink.Clear();
    }

    private async Task<LogEvent> AccessLineOfAsync(string path)
    {
        using var client = _factory.CreateClient();
        using var respuesta = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);
        respuesta.IsSuccessStatusCode.Should().BeTrue();
        return _factory.Sink.Events.Single(e =>
            e.MessageTemplate.Text.Contains("responded", StringComparison.Ordinal)
            && e.Properties.TryGetValue("RequestPath", out var valor)
            && Equals(((ScalarValue)valor).Value, path));
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/health/ready")]
    public async Task La_linea_de_acceso_de_una_sonda_correcta_va_en_Debug(string path)
    {
        var linea = await AccessLineOfAsync(path);

        linea.Level.Should().Be(LogEventLevel.Debug);
    }

    [Fact]
    public async Task La_linea_de_acceso_de_una_ruta_funcional_sigue_en_Information()
    {
        var linea = await AccessLineOfAsync(XmsApiFactory.ProbePath);

        linea.Level.Should().Be(LogEventLevel.Information);
    }

    private static LogEventLevel ByDefault(HttpContext context, double elapsed, Exception? exception) =>
        exception is not null || context.Response.StatusCode >= StatusCodes.Status500InternalServerError
            ? LogEventLevel.Error
            : LogEventLevel.Information;

    private static DefaultHttpContext Context(string path, int status)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Response.StatusCode = status;
        return context;
    }

    [Theory]
    [InlineData("/health/ready", StatusCodes.Status503ServiceUnavailable, LogEventLevel.Error)]
    [InlineData("/health", StatusCodes.Status404NotFound, LogEventLevel.Information)]
    [InlineData("/healthz", StatusCodes.Status200OK, LogEventLevel.Information)]
    [InlineData("/tms/orders", StatusCodes.Status200OK, LogEventLevel.Information)]
    public void Una_sonda_que_falla_u_otra_ruta_conserva_el_nivel_por_defecto(string path, int status, LogEventLevel expected)
    {
        var level = RequestLogLevels.QuietHealthProbes(ByDefault);

        level(Context(path, status), 1, null).Should().Be(expected);
    }

    [Fact]
    public void Una_sonda_con_excepcion_conserva_el_nivel_por_defecto()
    {
        var level = RequestLogLevels.QuietHealthProbes(ByDefault);

        level(Context("/health", StatusCodes.Status200OK), 1, new InvalidOperationException("x")).Should().Be(LogEventLevel.Error);
    }
}
