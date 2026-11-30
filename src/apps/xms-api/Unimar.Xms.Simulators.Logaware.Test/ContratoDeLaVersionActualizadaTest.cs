using System.Text.Json;
using FluentAssertions;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Simulators.Logaware.Test;

/// <summary>
/// El contrato ejecutable contra el «Ejemplo de solicitud» de la versión actualizada del PDF v3 (v0.2): presupuesto como objeto,
/// temperatura, transportista, <c>dctoRef</c> de la carga y <c>paquetes[]</c>.
/// </summary>
public sealed class ContratoDeLaVersionActualizadaTest : IAsyncLifetime
{
    private readonly SimulatorOptions _options = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero));
    private RunningSimulator _simulator = null!;
    private SimulatorClient _client = null!;

    public async ValueTask InitializeAsync()
    {
        _simulator = await RunningSimulator.StartAsync(_options, _time);
        _client = new SimulatorClient(_simulator, _options);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _simulator.DisposeAsync();
    }

    private static JsonElement ExampleHeader() => JsonDocument.Parse(LogawareSimulatorApp.Example()).RootElement.GetProperty("cabecera")[0].Clone();

    [Fact]
    public void El_ejemplo_actualizado_trae_los_campos_nuevos_de_la_v0_2()
    {
        var header = ExampleHeader();

        header.TryGetProperty("temperatura", out _).Should().BeTrue();
        header.TryGetProperty("transportistaDctoIdentidadNumero", out _).Should().BeTrue();
        header.GetProperty("presupuesto").ValueKind.Should().Be(JsonValueKind.Object);
        header.GetProperty("presupuesto").EnumerateObject().Should().HaveCount(10);
        header.TryGetProperty("paquetes", out var packages).Should().BeTrue();
        packages.GetArrayLength().Should().Be(1);
        header.GetProperty("carga")[0].TryGetProperty("dctoRef", out _).Should().BeTrue();
        header.TryGetProperty("presupuestoNotas", out _).Should().BeFalse("en la v0.2 las notas del presupuesto están dentro del objeto");
    }

    [Fact]
    public void El_contrato_acepta_el_ejemplo_del_proveedor_tal_cual()
    {
        OrtContract.Check(ExampleHeader()).Should().BeEmpty();
    }

    public static TheoryData<string, string, string> Faults => new()
    {
        { "temperatura como texto", """{"temperatura":"fría"}""", "temperatura" },
        { "temperatura que no cabe en NUMERIC(8,2)", """{"temperatura":1000000}""", "temperatura" },
        { "presupuesto que no es un objeto", """{"presupuesto":"PEN"}""", "presupuesto: debe ser un objeto" },
        { "moneda de cuatro letras", """{"presupuesto":{"presupuestoMonedaAbreviatura":"PENS"}}""", "presupuestoMonedaAbreviatura: excede 3" },
        { "indicador que no es booleano", """{"presupuesto":{"ordenVentaCreacionAutomatica":"si"}}""", "ordenVentaCreacionAutomatica: debe ser booleano" },
        { "transportista de 21 caracteres", """{"transportistaDctoIdentidadNumero":"123456789012345678901"}""", "transportistaDctoIdentidadNumero: excede 20" },
    };

    [Theory]
    [MemberData(nameof(Faults))]
    public async Task El_contrato_rechaza_lo_que_la_v0_2_define_mal(string caso, string patch, string expected)
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(Orders.Valid("E-V02", header => Merge(header, patch)), token);

        reply.Status.Should().Be(400, caso);
        reply.Json.GetProperty("errores").EnumerateArray().Select(e => e.GetString()).Should().Contain(e => e!.Contains(expected), caso);
    }

    [Fact]
    public async Task El_contrato_acepta_el_presupuesto_la_temperatura_el_transportista_y_el_dctoRef_bien_formados()
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(Orders.Valid("E-V02-OK", header =>
        {
            Merge(header, """{"temperatura":-0.5,"transportistaDctoIdentidadNumero":"20512345671","presupuesto":{"presupuestoMonedaAbreviatura":"PEN","ordenVentaCreacionAutomatica":true}}""");
            header["carga"] = new object[] { new { nombre = "Contenedor 40RH", dctoRef = "BKG123456", undCantidadNombre = "Contenedor", cantidad = 2, peso = 40000.5, volumen = 134.6 } };
        }), token);

        reply.Status.Should().Be(200);
        reply.Json.GetProperty("resultado").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Un_dctoRef_de_carga_de_21_caracteres_se_rechaza()
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(Orders.Valid("E-V02-REF", header =>
            header["carga"] = new object[] { new { nombre = "Contenedor 40RH", dctoRef = new string('B', 21), undCantidadNombre = "Contenedor", cantidad = 2, peso = 1.5, volumen = 1.5 } }), token);

        reply.Status.Should().Be(400);
        reply.Json.GetProperty("errores").EnumerateArray().Select(e => e.GetString()).Should().Contain(e => e!.Contains("dctoRef: excede 20", StringComparison.Ordinal));
    }

    private static void Merge(Dictionary<string, object?> header, string patch)
    {
        foreach (var property in JsonDocument.Parse(patch).RootElement.EnumerateObject())
        {
            header[property.Name] = property.Value.Clone();
        }
    }
}
