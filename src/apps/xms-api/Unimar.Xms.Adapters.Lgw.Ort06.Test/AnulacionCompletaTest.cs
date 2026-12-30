using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Orders;
using Unimar.Xms.TestSupport;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// LOGAWARE pide para anular la orden íntegra con el evento «C» y un correo de contacto (UNITST, 2026-12-29). La orden sale de la foto del
/// envío; el correo, de quien anula, porque la foto no guarda el de quien transfirió.
/// </summary>
public sealed class AnulacionCompletaTest
{
    private const string Fallback = "operaciones@unimar.example";

    private static JsonObject LastBody(Harness harness) => JsonNode.Parse(harness.Simulator.State.LastBodyOf("SIM-ACC-001")!)!.AsObject();

    [Fact]
    public async Task La_anulacion_manda_la_misma_orden_que_el_alta_con_el_evento_C_y_el_correo_de_quien_anula()
    {
        await using var harness = await Harness.StartAsync();
        var created = (await harness.RunAsync(Samples.SentBy(SilPhoto.SenderEmail))).Should().BeOfType<OrderAccepted>().Subject;
        var upsert = LastBody(harness);

        var cancelled = (await harness.RunAsync(Samples.Cancellation())).Should().BeOfType<OrderAccepted>().Subject;

        cancelled.OrtNumber.Should().Be(created.OrtNumber);
        var cancel = LastBody(harness);
        cancel["evento"]!.GetValue<string>().Should().Be("C");
        cancel["contactoMail"]!.GetValue<string>().Should().Be(SilPhoto.CancellerEmail);
        cancel.Remove("evento");
        cancel["contactoMail"] = upsert["contactoMail"]!.DeepClone();
        JsonNode.DeepEquals(cancel, upsert).Should().BeTrue("LOGAWARE pide el íntegro de la orden");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("no-es-un-correo")]
    public async Task Si_quien_anula_no_tiene_un_correo_valido_viaja_el_de_por_omision(string? canceller)
    {
        await using var harness = await Harness.StartAsync(new HarnessSettings { Adapter = o => o.DefaultContact = new Ort06DefaultContact { Mail = Fallback } });
        await harness.RunAsync(Samples.SentBy(SilPhoto.SenderEmail));

        (await harness.RunAsync(Samples.Cancellation(senderEmail: canceller))).Should().BeOfType<OrderAccepted>();

        LastBody(harness)["contactoMail"]!.GetValue<string>().Should().Be(Fallback);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("maria.quispe@@unimar.example")]
    public async Task Sin_ningun_correo_valido_la_anulacion_se_rechaza_sin_gastar_llamadas_y_el_motivo_habla_de_quien_anula(string? canceller)
    {
        await using var harness = await Harness.StartAsync();

        var rejected = (await harness.RunAsync(Samples.Cancellation(senderEmail: canceller))).Should().BeOfType<OrderRejected>().Subject;

        rejected.Code.Should().Be("ort06.contact.mail.missing");
        rejected.Origin.Should().Be(RejectionOrigin.XmsValidation);
        rejected.Reason.Should().Be("El usuario que anula la orden no tiene un correo válido registrado.");
        harness.Simulator.State.Arrivals.Should().BeEmpty();
    }

    [Fact]
    public async Task Con_la_exigencia_apagada_la_anulacion_sin_correo_viaja_sin_el_campo()
    {
        await using var harness = await Harness.StartAsync(new HarnessSettings { Adapter = o => o.RequireContactMail = false, Simulator = o => o.RequireContactMail = false });
        await harness.RunAsync(Samples.SentBy(SilPhoto.SenderEmail));

        (await harness.RunAsync(Samples.Cancellation(senderEmail: null))).Should().BeOfType<OrderAccepted>();

        LastBody(harness).ContainsKey("contactoMail").Should().BeFalse();
    }

    [Theory]
    [InlineData("2020-01-10T18:00:00Z", "2020-01-11T22:00:00Z", true)]    // ya pasaron
    [InlineData("2026-12-01T18:00:00Z", "2026-12-01T10:00:00Z", false)]   // el cut-off es anterior al llenado
    public async Task Unas_citas_pasadas_o_incoherentes_no_impiden_anular(string filling, string cutOff, bool upsertAccepted)
    {
        await using var harness = await Harness.StartAsync();
        await harness.RunAsync(Samples.SentBy(SilPhoto.SenderEmail));
        var data = Samples.Mutate(d =>
        {
            d["citas"]!["llenado"]!["inicio"] = filling;
            d["citas"]!["cutOff"] = cutOff;
        });

        (await harness.RunAsync(Samples.SentBy(SilPhoto.SenderEmail, data)) is OrderAccepted).Should().Be(upsertAccepted);
        (await harness.RunAsync(Samples.Cancellation(data))).Should().BeOfType<OrderAccepted>();
    }
}
