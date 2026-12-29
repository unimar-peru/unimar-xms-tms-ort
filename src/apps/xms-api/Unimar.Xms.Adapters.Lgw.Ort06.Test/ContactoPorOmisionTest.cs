using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Simulators.Logaware;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// El contacto por omisión de ORT-06 (<c>Xms:Adapters:LGW-ORT-06:DefaultContact</c>). El Swagger declara <c>contactoMail</c> opcional, pero
/// LOGAWARE rechazó una orden sin él (prueba real contra UNITST del 2026-12-18): cuando la orden no trae contacto viaja el configurado;
/// si la trae, gana la de la orden; sin configurar, no viaja nada (como antes). El correo de quien transfiere va aparte
/// (<see cref="CorreoDeQuienTransfiereTest"/>): aquí no lo hay.
/// </summary>
public sealed class ContactoPorOmisionTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private static JsonObject WithoutContact() => Samples.Mutate(d => d["cliente"]!.AsObject().Remove("contacto"));

    private static Ort06Options Configured() => Samples.Options(o => o.DefaultContact = new Ort06DefaultContact
    {
        Name = " Operaciones UNIMAR ",
        Mail = "operaciones@unimar.example",
        Mobile = "999-000-111",
    });

    private static async Task<JsonObject> BodyAsync(JsonObject data, Ort06Options options)
    {
        var homologated = await Samples.Homologator(Samples.Catalog(), options).HomologateAsync(Samples.Request(data), Cancel);
        homologated.IsSuccess.Should().BeTrue(homologated.IsFailure ? homologated.Error.Message : string.Empty);
        return JsonNode.Parse(Ort06Translator.Default.Translate(homologated.Value).Value.Body)!.AsObject();
    }

    [Fact]
    public async Task Sin_contacto_en_la_orden_viaja_el_contacto_por_omision_normalizado()
    {
        var body = await BodyAsync(WithoutContact(), Configured());

        body["contactoNombre"]!.GetValue<string>().Should().Be("Operaciones UNIMAR");
        body["contactoMail"]!.GetValue<string>().Should().Be("operaciones@unimar.example");
        body["contactoCelular"]!.GetValue<string>().Should().Be("999000111");
        OrtContract.Check(JsonDocument.Parse(body.ToJsonString()).RootElement).Should().BeEmpty();
    }

    [Fact]
    public async Task Sin_contacto_por_omision_ni_en_la_orden_no_viaja_ningun_contacto()
    {
        var body = await BodyAsync(WithoutContact(), Samples.Options());

        body.Select(p => p.Key).Should().NotContain(["contactoNombre", "contactoMail", "contactoCelular"]);
    }

    [Fact]
    public async Task Si_la_orden_trae_contacto_gana_el_de_la_orden()
    {
        var body = await BodyAsync(Samples.Data(), Configured());

        body["contactoNombre"]!.GetValue<string>().Should().Be("Juan Perez");
        body["contactoMail"]!.GetValue<string>().Should().Be("jperez@cliente.pe");
        body["contactoCelular"]!.GetValue<string>().Should().Be("999123456");
    }

    [Fact]
    public async Task Un_contacto_vacio_en_la_orden_cuenta_como_sin_contacto()
    {
        var data = Samples.Mutate(d => d["cliente"]!["contacto"] = new JsonObject { ["nombre"] = " ", ["correo"] = "", ["celular"] = null });

        var body = await BodyAsync(data, Configured());

        body["contactoMail"]!.GetValue<string>().Should().Be("operaciones@unimar.example");
    }

    [Theory]
    [InlineData("no-es-un-correo")]
    [InlineData("a b@unimar.example")]
    [InlineData("operaciones@unimar")]
    [InlineData("operaciones@@unimar.example")]
    public void Un_correo_por_omision_mal_formado_impide_arrancar(string mail)
    {
        Samples.Options(o => o.DefaultContact.Mail = mail).Problems()
            .Should().Contain(p => p.StartsWith("DefaultContact:Mail", StringComparison.Ordinal));
    }

    [Fact]
    public void Los_limites_del_Swagger_se_aplican_al_contacto_por_omision()
    {
        var problems = Samples.Options(o => o.DefaultContact = new Ort06DefaultContact
        {
            Name = new string('n', 21),
            Mail = new string('m', 50) + "@unimar.example",
            Mobile = new string('9', 21),
        }).Problems();

        problems.Should().Contain(p => p.StartsWith("DefaultContact:Name", StringComparison.Ordinal))
            .And.Contain(p => p.StartsWith("DefaultContact:Mail", StringComparison.Ordinal))
            .And.Contain(p => p.StartsWith("DefaultContact:Mobile", StringComparison.Ordinal));
    }

    [Fact]
    public void Vacio_o_bien_formado_el_contacto_por_omision_es_valido()
    {
        Samples.Options().Problems().Should().NotContain(p => p.StartsWith("DefaultContact", StringComparison.Ordinal));
        Configured().Problems().Should().NotContain(p => p.StartsWith("DefaultContact", StringComparison.Ordinal));
        Samples.Options(o => o.DefaultContact = new Ort06DefaultContact { Name = string.Empty, Mail = string.Empty, Mobile = string.Empty }).Problems()
            .Should().NotContain(p => p.StartsWith("DefaultContact", StringComparison.Ordinal), "así viaja el archivo del host");
    }

    [Fact]
    public async Task Con_LOGAWARE_que_exige_el_correo_la_orden_sin_contacto_se_rechaza_y_con_el_contacto_por_omision_se_acepta()
    {
        await using (var strict = await Harness.StartAsync(new HarnessSettings { Simulator = o => o.RequireContactMail = true, Adapter = o => o.RequireContactMail = false }))
        {
            var rejected = (await strict.RunAsync(Samples.SentBy(null, WithoutContact()))).Should().BeOfType<OrderRejected>().Subject;
            rejected.Reason.Should().Contain("Correo de contacto");
        }

        await using var configured = await Harness.StartAsync(new HarnessSettings
        {
            Simulator = o => o.RequireContactMail = true,
            Adapter = o => o.DefaultContact = new Ort06DefaultContact { Mail = "operaciones@unimar.example" },
        });

        (await configured.RunAsync(Samples.SentBy(null, WithoutContact()))).Should().BeOfType<OrderAccepted>();
        JsonNode.Parse(configured.Simulator.State.LastBodyOf("SIM-ACC-001")!)!["contactoMail"]!.GetValue<string>().Should().Be("operaciones@unimar.example");
    }
}
