using System.Text.Json;
using FluentAssertions;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>
/// La clasificación de lo que responde LOGAWARE (B-08): por código HTTP, por el sobre real <c>{"errors", "data", "isSuccess"}</c>
/// y, para refinar, por el texto de los errores.
/// </summary>
public sealed class ReplyReaderTest
{
    private static LogawareReply Read(int status, string body, IEnumerable<ErrorRule>? rules = null) =>
        new LogawareReplyReader(LogawareErrorCatalog.With(rules ?? [])).Read(new RawReply(status, body));

    private static readonly ErrorRule[] Specific =
    [
        new(@"planificad", ReplyKind.Business, "lgw.x.planned"),
        new(@"cliente.*(no existe|no se encontr|no registrad)|no existe.*cliente", ReplyKind.Business, "lgw.x.customer"),
    ];

    [Fact]
    public void Una_respuesta_2xx_con_isSuccess_verdadero_es_exito_con_el_cuerpo()
    {
        var reply = Read(200, """{"errors":[],"data":{"numero":"ORT0000001"},"isSuccess":true}""");

        reply.Kind.Should().Be(ReplyKind.Success);
        reply.Body!.Value.GetProperty("data").GetProperty("numero").GetString().Should().Be("ORT0000001");
        reply.Messages.Should().BeEmpty();
    }

    [Theory]
    [InlineData("""{"errors":["falta algo"],"isSuccess":false}""")]
    [InlineData("""{"isSuccess":false}""")]
    [InlineData("""{"errors":[{"mensaje":"falta algo"}],"isSuccess":false}""")]
    [InlineData("""{"errors":[{"message":"falta algo"}],"isSuccess":false}""")]
    public void Una_respuesta_200_con_isSuccess_falso_es_un_rechazo_de_negocio(string body)
    {
        Read(200, body).Kind.Should().Be(ReplyKind.Business);
    }

    [Fact]
    public void Un_200_con_isSuccess_falso_es_rechazo_de_negocio_con_sus_errors()
    {
        var reply = Read(200, """{"errors":["El campo localRecojoLongitud es obligatorio.","Otro"],"isSuccess":false}""");

        reply.Kind.Should().Be(ReplyKind.Business);
        reply.Code.Should().Be(LogawareReplyReader.Rejected);
        reply.Messages.Should().Equal("El campo localRecojoLongitud es obligatorio.", "Otro");
    }

    [Theory]
    [InlineData("""{"errors":[]}""")]
    [InlineData("""{"data":[]}""")]
    [InlineData("""{"isSuccess":"true"}""")]
    [InlineData("""{"isSuccess":null}""")]
    [InlineData("""{"resultado":true,"numero":"ORT0000001","errores":[]}""")]
    [InlineData("""{"errors":["falta algo"]}""")]
    public void Un_200_sin_isSuccess_queda_sin_clasificar(string body)
    {
        var reply = Read(200, body);

        reply.Kind.Should().Be(ReplyKind.Unclassified, "ante la duda, falla técnica (D-038): el sobre antiguo con «resultado» ya no es éxito");
        reply.Code.Should().Be("lgw.unclassified");
    }

    [Fact]
    public void El_400_real_con_errors_e_isSuccess_falso_es_rechazo_de_negocio_con_sus_mensajes()
    {
        var reply = Read(400, """{"errors":["El campo presupuestoMonedaAbreviatura es obligatorio."],"isSuccess":false}""");

        reply.Kind.Should().Be(ReplyKind.Business);
        reply.Messages.Should().Equal("El campo presupuestoMonedaAbreviatura es obligatorio.");
    }

    [Fact]
    public void Los_errores_pueden_ser_textos_u_objetos_y_el_motivo_los_une()
    {
        var reply = Read(400, """{"errors":["uno",{"descripcion":"dos"},{"error":"tres"},{"otro":1},7],"isSuccess":false}""");

        reply.Messages.Should().Equal("uno", "dos", "tres");
        reply.Reason.Should().Be("uno; dos; tres");
        reply.Code.Should().Be(LogawareReplyReader.Rejected);
    }

    [Theory]
    [InlineData(400, ReplyKind.Business)]
    [InlineData(409, ReplyKind.Business)]
    [InlineData(422, ReplyKind.Business)]
    [InlineData(401, ReplyKind.Authentication)]
    [InlineData(403, ReplyKind.Transient)]
    [InlineData(404, ReplyKind.Transient)]
    [InlineData(408, ReplyKind.Transient)]
    [InlineData(429, ReplyKind.Transient)]
    [InlineData(500, ReplyKind.Transient)]
    [InlineData(503, ReplyKind.Transient)]
    [InlineData(418, ReplyKind.Unclassified)]
    [InlineData(405, ReplyKind.Unclassified)]
    public void El_codigo_HTTP_decide_el_tratamiento(int status, ReplyKind expected)
    {
        Read(status, string.Empty).Kind.Should().Be(expected);
    }

    [Fact]
    public void Ante_la_duda_una_respuesta_que_no_es_JSON_o_no_es_objeto_queda_sin_clasificar()
    {
        Read(200, "<html>").Kind.Should().Be(ReplyKind.Unclassified);
        Read(200, "[1,2]").Kind.Should().Be(ReplyKind.Unclassified);
        Read(200, string.Empty).Kind.Should().Be(ReplyKind.Unclassified);
        Read(200, "<html>").Code.Should().Be("lgw.unclassified");
    }

    [Theory]
    [InlineData("Token inválido o vencido")]
    [InlineData("La sesión ha expirado")]
    [InlineData("No autorizado")]
    [InlineData("Unauthorized")]
    public void Un_texto_de_sesion_invalida_en_una_respuesta_de_negocio_se_trata_como_autenticacion(string message)
    {
        var reply = Read(200, JsonSerializer.Serialize(new { errors = new[] { message }, isSuccess = false }));

        reply.Kind.Should().Be(ReplyKind.Authentication);
        reply.Code.Should().Be("lgw.auth.expired");
    }

    [Fact]
    public void Un_texto_de_indisponibilidad_se_trata_como_falla_tecnica()
    {
        Read(400, """{"errors":["Servicio no disponible, intente más tarde"],"isSuccess":false}""").Kind.Should().Be(ReplyKind.Transient);
    }

    [Fact]
    public void Las_reglas_propias_del_adaptador_tienen_prioridad_sobre_las_comunes()
    {
        var rules = new[] { new ErrorRule("planificad", ReplyKind.Business, "lgw.ort06.already_planned") };

        var reply = Read(400, """{"errors":["La orden ya está planificada. No autorizado."],"isSuccess":false}""", rules);

        reply.Kind.Should().Be(ReplyKind.Business);
        reply.Code.Should().Be("lgw.ort06.already_planned");
    }

    [Fact]
    public void El_motivo_sin_mensajes_dice_el_codigo_HTTP_y_un_motivo_largo_se_acota()
    {
        Read(400, string.Empty).Reason.Should().Be("LOGAWARE respondió HTTP 400.");
        var longMessage = new string('x', 2000);

        Read(400, JsonSerializer.Serialize(new { errors = new[] { longMessage }, isSuccess = false })).Reason.Length.Should().Be(LogawareReply.MaxReasonLength);
    }

    [Fact]
    public void El_catalogo_sin_coincidencia_devuelve_null_y_rechaza_argumentos_nulos()
    {
        LogawareErrorCatalog.With([]).Match(["algo sin relación"]).Should().BeNull();
        FluentActions.Invoking(() => LogawareErrorCatalog.With([]).Match(null!)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => new LogawareReplyReader(LogawareErrorCatalog.With([])).Read(null!)).Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void El_clasificador_trata_la_indisponibilidad_como_infraestructura_y_el_resto_como_sin_clasificar()
    {
        var classifier = new LogawareErrorClassifier();

        classifier.Classify(new LogawareUnavailableException("caído")).Should().Be(Unimar.Xms.Application.Pipeline.ErrorClass.Unavailable);
        classifier.Classify(new LogawareProtocolException("raro")).Should().Be(Unimar.Xms.Application.Pipeline.ErrorClass.Unclassified);
        classifier.Classify(new InvalidOperationException()).Should().Be(Unimar.Xms.Application.Pipeline.ErrorClass.Unclassified);
    }

    [Theory]
    [InlineData("token ", 500_000)]
    [InlineData("sesion ", 500_000)]
    [InlineData("cliente ", 500_000)]
    public void Un_mensaje_hostil_y_enorme_se_clasifica_sin_retroceso_ni_plazo_vencido(string prefix, int length)
    {
        var hostile = prefix + new string(' ', length) + "!";
        var catalog = LogawareErrorCatalog.With(Specific);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        var rule = catalog.Match([hostile]);

        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        rule.Should().BeNull();
    }

    [Fact]
    public void Un_patron_clasico_de_ReDoS_en_una_regla_no_explota_con_un_mensaje_largo()
    {
        var catalog = new LogawareErrorCatalog([new ErrorRule(@"^(a+)+$", ReplyKind.Business, "x.redos")]);
        var message = new string('a', LogawareErrorCatalog.MaxMatchedLength - 1) + "!" + new string('a', 50_000);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        catalog.Match([message]).Should().BeNull();

        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Lo_que_pasa_del_largo_maximo_no_decide_la_clasificacion_y_lo_que_cabe_si()
    {
        var catalog = LogawareErrorCatalog.With([]);
        var late = new string('x', LogawareErrorCatalog.MaxMatchedLength) + " token vencido";
        var early = "token vencido " + new string('x', 100_000);

        catalog.Match([late]).Should().BeNull();
        catalog.Match([early])!.Kind.Should().Be(ReplyKind.Authentication);
    }

    [Fact]
    public async Task La_clasificacion_concurrente_bajo_carga_es_estable()
    {
        var catalog = LogawareErrorCatalog.With(Specific);
        var hostile = "autentic " + new string(' ', 20_000) + "!";

        var results = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => Task.Run(() => catalog.Match([hostile, "Sesión expirada"])?.Code)));

        results.Should().OnlyContain(code => code == "lgw.auth.expired");
    }
}
