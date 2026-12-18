using System.Text.Json;
using FluentAssertions;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Simulators.Logaware.Test;

/// <summary>
/// El contrato ejecutable contra el esquema del Swagger de LOGAWARE (extracto literal incrustado en el simulador): orden plana,
/// listas <c>cargas</c>, <c>localRecojos</c>, <c>lugarEntregas</c> y <c>planes</c>, <c>presupuesto</c> como lista con indicadores de
/// texto y moneda obligatoria, máximos y mínimos numéricos, y rechazo de todo campo que el Swagger no declara.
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

    [Fact]
    public void El_extracto_incrustado_es_el_de_ORT_06_del_Swagger_de_test_api()
    {
        var swagger = JsonDocument.Parse(OrtContract.Swagger()).RootElement;

        swagger.GetProperty("servers")[0].GetProperty("url").GetString().Should().Be("/test-api");
        swagger.GetProperty("paths").GetProperty("/api/TransportOrder/TransportOrder-06").GetProperty("post").GetProperty("operationId").GetString().Should().Be("TransportOrder-06");
        OrtContract.RequiredOf(OrtContract.RequestSchema).Should().BeEquivalentTo(
            "categoriaCargaCodigoERP", "categoriaCargaNombre", "centroCostoCodigo", "clienteDctoIdentidadNumero", "entregaTotalUnViaje", "ftlltl",
            "prioridadNombre", "puntoaPunto", "tipoCargaCodigoERP", "tipoCargaNombre", "valor");
        OrtContract.PropertiesOf(OrtContract.RequestSchema).Should().Contain(["cargas", "localRecojos", "lugarEntregas", "planes", "presupuesto"])
            .And.NotContain(["cabecera", "carga", "recojo", "entrega", "plan"]);
    }

    [Fact]
    public void El_contrato_acepta_el_ejemplo_UNITST_tal_cual()
    {
        OrtContract.Check(JsonDocument.Parse(LogawareSimulatorApp.Example()).RootElement).Should().BeEmpty();
    }

    public static TheoryData<string, string, string> Faults => new()
    {
        { "campo que no existe en el Swagger", """{"ortRECLocalLongitud":"0.0"}""", "ortRECLocalLongitud: no existe en el esquema de ORT-06." },
        { "envoltorio del PDF v3", """{"cabecera":[]}""", "cabecera: no existe en el esquema de ORT-06." },
        { "temperatura como texto", """{"temperatura":"fría"}""", "temperatura: debe ser numérico." },
        { "presupuesto que no es una lista", """{"presupuesto":{"presupuestoMonedaAbreviatura":"PEN"}}""", "presupuesto: debe ser una lista." },
        { "presupuesto sin moneda", """{"presupuesto":[{"ordenVentaCreacionAutomatica":"S"}]}""", "presupuesto[0].presupuestoMonedaAbreviatura: obligatorio." },
        { "indicador que no es texto", """{"presupuesto":[{"presupuestoMonedaAbreviatura":"PEN","ordenVentaCreacionAutomatica":true}]}""", "presupuesto[0].ordenVentaCreacionAutomatica: debe ser texto." },
        { "transportista de 21 caracteres", """{"transportistaDctoIdentidadNumero":"123456789012345678901"}""", "transportistaDctoIdentidadNumero: excede 20 caracteres." },
        { "ftlltl vacío", """{"ftlltl":""}""", "ftlltl: obligatorio." },
        { "booleano como texto", """{"puntoaPunto":"false"}""", "puntoaPunto: debe ser booleano." },
        { "datosAdicionales con un dato que no existe", """{"datosAdicionales":{"dato21":"x"}}""", "datosAdicionales.dato21: no existe en el esquema de ORT-06." },
        { "obligatorio nulo", """{"centroCostoCodigo":null}""", "centroCostoCodigo: obligatorio." },
    };

    [Theory]
    [MemberData(nameof(Faults))]
    public async Task El_simulador_rechaza_lo_que_el_Swagger_no_admite(string caso, string patch, string expected)
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(Orders.Valid("E-SW", order => Merge(order, patch)), token);

        reply.Status.Should().Be(400, caso);
        reply.Errors.Should().Contain(expected, caso);
    }

    [Fact]
    public async Task El_simulador_rechaza_un_campo_que_no_existe_en_el_Swagger()
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(Orders.Valid("E-SW-X", order => order["campoInventado"] = "x"), token);

        reply.Status.Should().Be(400);
        reply.Errors.Should().ContainSingle().Which.Should().Be("campoInventado: no existe en el esquema de ORT-06.");
    }

    [Fact]
    public async Task Una_carga_con_peso_por_encima_del_maximo_del_Swagger_se_rechaza()
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(Orders.Valid("E-SW-P", order =>
            order["cargas"] = new object[] { new { nombre = "Contenedor 40RH", undCantidadNombre = "Contenedor", cantidad = 50, peso = 1_100_000, volumen = 134.6 } }), token);

        reply.Status.Should().Be(400);
        reply.Errors.Should().Contain("cargas[0].peso: mayor que el máximo 999999.99.");
    }

    [Fact]
    public async Task El_contrato_acepta_el_presupuesto_la_temperatura_el_transportista_y_el_dctoRef_bien_formados()
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(Orders.Valid("E-SW-OK", order =>
        {
            Merge(order, """{"temperatura":-0.5,"aireAcondicionado":true,"transportistaDctoIdentidadNumero":"20601258481","presupuesto":[{"presupuestoMonedaAbreviatura":"PEN","ordenVentaCreacionAutomatica":"S"}],"datosAdicionales":{"dato01":"MSC"}}""");
            order["cargas"] = new object[] { new { nombre = "Contenedor 40RH", dctoRef = "BKG123456", undCantidadNombre = "Contenedor", cantidad = 2, peso = 40000.5, volumen = 134.6 } };
        }), token);

        reply.Status.Should().Be(200, reply.Body);
        reply.Json.GetProperty("isSuccess").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public void La_anulacion_es_laxa_por_omision_pero_no_admite_campos_desconocidos()
    {
        var cancel = JsonDocument.Parse("""{"clienteDctoIdentidadNumero":"20100412447","erpCodigo":"E-1","evento":"C","notas":"motivo"}""").RootElement;
        var unknown = JsonDocument.Parse("""{"clienteDctoIdentidadNumero":"20100412447","erpCodigo":"E-1","evento":"C","motivo":"x"}""").RootElement;

        OrtContract.Check(cancel).Should().BeEmpty("SUPUESTO: la anulación solo con clave, cliente y motivo");
        OrtContract.Check(cancel, cancelRequiresFullOrder: true).Should().HaveCount(10, "el Swagger exige los 11 obligatorios y el cliente ya viene");
        OrtContract.Check(unknown).Should().ContainSingle().Which.Should().Be("motivo: no existe en el esquema de ORT-06.");
    }

    [Fact]
    public async Task Con_RequireContactMail_el_alta_sin_correo_de_contacto_se_rechaza_como_en_LOGAWARE()
    {
        _options.RequireContactMail = true;
        var token = await _client.LoginAsync();

        var without = await _client.OrderAsync(Orders.Valid("E-MAIL-1"), token);
        var with = await _client.OrderAsync(Orders.Valid("E-MAIL-2", order => order["contactoMail"] = "operaciones@unimar.example"), token);

        without.Status.Should().Be(400);
        without.Errors.Should().Contain("El campo 'Correo de contacto' no tiene un formato válido.");
        with.Status.Should().Be(200, with.Body);
        (await _client.OrderAsync(Orders.Cancel("E-MAIL-2"), token)).Status.Should().Be(200, "la anulación no lo exige");
    }

    [Fact]
    public async Task Un_correo_de_contacto_mal_formado_se_rechaza_por_el_formato_email_del_Swagger()
    {
        var token = await _client.LoginAsync();

        var reply = await _client.OrderAsync(Orders.Valid("E-MAIL-3", order => order["contactoMail"] = "no-es-correo"), token);

        reply.Status.Should().Be(400);
        reply.Errors.Should().Contain("contactoMail: formato de correo inválido.");
    }

    private static void Merge(Dictionary<string, object?> order, string patch)
    {
        foreach (var property in JsonDocument.Parse(patch).RootElement.EnumerateObject())
        {
            order[property.Name] = property.Value.Clone();
        }
    }
}
