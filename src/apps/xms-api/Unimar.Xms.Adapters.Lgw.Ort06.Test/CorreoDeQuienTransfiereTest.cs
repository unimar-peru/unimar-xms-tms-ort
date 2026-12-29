using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// <c>contactoMail</c> es el correo de quien transfirió la orden en SIL (<c>dispatch.senderEmail</c>). Si falta o no es válido viaja el de
/// <c>DefaultContact</c> y, sin ninguno, la orden se rechaza antes de llamar, salvo con <c>RequireContactMail</c> en falso.
/// </summary>
public sealed class CorreoDeQuienTransfiereTest
{
    private const string Sender = "maria.quispe@unimar.example";
    private const string Fallback = "operaciones@unimar.example";
    private const string Missing = "ort06.contact.mail.missing";

    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    public static TheoryData<string?> Unusable => new()
    {
        (string?)null, string.Empty, "  ", "no-es-un-correo", "a b@unimar.example", "maria@unimar", "maria@@unimar.example", "Maria <maria@unimar.example>",
        new string('m', 46) + "@unimar.example",
    };

    private static void WithFallback(Ort06Options options) =>
        options.DefaultContact = new Ort06DefaultContact { Name = "Operaciones UNIMAR", Mail = Fallback, Mobile = "999-000-111" };

    private static async Task<JsonObject> BodyAsync(OrderRequest request, Ort06Options options)
    {
        var validated = new Ort06Validator(options).Validate(request);
        validated.IsSuccess.Should().BeTrue(validated.IsFailure ? validated.Error.Message : string.Empty);
        var homologated = await Samples.Homologator(Samples.Catalog(), options).HomologateAsync(validated.Value, Cancel);
        homologated.IsSuccess.Should().BeTrue(homologated.IsFailure ? homologated.Error.Message : string.Empty);
        return JsonNode.Parse(Translation.Ort06Translator.Default.Translate(homologated.Value).Value.Body)!.AsObject();
    }

    private static string? Text(JsonObject body, string name) => body[name]?.GetValue<string>();

    [Fact]
    public async Task Viaja_el_correo_de_quien_transfiere_y_sin_contacto_por_omision_no_viajan_nombre_ni_celular()
    {
        var body = await BodyAsync(Samples.SentBy($" {Sender} "), Samples.Options());

        Text(body, "contactoMail").Should().Be(Sender);
        body.Select(p => p.Key).Should().NotContain(["contactoNombre", "contactoCelular"]);
    }

    [Fact]
    public async Task El_correo_de_quien_transfiere_gana_al_de_por_omision_y_el_nombre_y_el_celular_siguen_viajando()
    {
        var body = await BodyAsync(Samples.SentBy(Sender), Samples.Options(WithFallback));

        Text(body, "contactoMail").Should().Be(Sender);
        Text(body, "contactoNombre").Should().Be("Operaciones UNIMAR");
        Text(body, "contactoCelular").Should().Be("999000111");
    }

    [Fact]
    public async Task Un_correo_de_60_caracteres_todavia_viaja()
    {
        var longest = new string('m', 45) + "@unimar.example";

        Text(await BodyAsync(Samples.SentBy(longest), Samples.Options(WithFallback)), "contactoMail").Should().HaveLength(60).And.Be(longest);
    }

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task Si_el_de_quien_transfiere_falta_o_no_es_valido_viaja_el_de_por_omision(string? sender)
    {
        Text(await BodyAsync(Samples.SentBy(sender), Samples.Options(WithFallback)), "contactoMail").Should().Be(Fallback);
    }

    [Fact]
    public async Task El_correo_del_contacto_de_la_orden_gana_a_todos_y_un_contacto_sin_correo_conserva_su_nombre()
    {
        var options = Samples.Options(WithFallback);
        async Task<JsonObject> Homologated(JsonObject data)
        {
            var result = await Samples.Homologator(Samples.Catalog(), options).HomologateAsync(Samples.Request(data) with { SenderEmail = Sender }, Cancel);
            return JsonNode.Parse(Translation.Ort06Translator.Default.Translate(result.Value).Value.Body)!.AsObject();
        }

        var own = await Homologated(Samples.Data());
        var withoutMail = await Homologated(Samples.Mutate(d => d["cliente"]!["contacto"]!.AsObject().Remove("correo")));

        Text(own, "contactoMail").Should().Be("jperez@cliente.pe");
        Text(withoutMail, "contactoMail").Should().Be(Sender);
        Text(withoutMail, "contactoNombre").Should().Be("Juan Perez");
        Text(withoutMail, "contactoCelular").Should().Be("999123456");
    }

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task Sin_ningun_correo_valido_se_rechaza_sin_gastar_ninguna_llamada_y_el_motivo_no_lleva_el_correo(string? sender)
    {
        await using var harness = await Harness.StartAsync();

        var rejected = (await harness.RunAsync(Samples.SentBy(sender))).Should().BeOfType<OrderRejected>().Subject;

        rejected.Code.Should().Be(Missing);
        rejected.Origin.Should().Be(RejectionOrigin.XmsValidation);
        rejected.Reason.Should().Be("El usuario que transfirió la orden no tiene un correo válido registrado.");
        harness.Simulator.State.Arrivals.Should().BeEmpty("ni la sesión ni CLI-01: el rechazo no gasta cupo");
    }

    [Fact]
    public async Task Con_la_exigencia_apagada_la_orden_sin_correo_viaja_sin_el_campo()
    {
        await using var harness = await Harness.StartAsync(new HarnessSettings { Adapter = o => o.RequireContactMail = false });

        (await harness.RunAsync(Samples.SentBy("no-es-un-correo"))).Should().BeOfType<OrderAccepted>();

        JsonNode.Parse(harness.Simulator.State.LastBodyOf("SIM-ACC-001")!)!.AsObject().ContainsKey("contactoMail").Should().BeFalse();
    }

    [Fact]
    public async Task La_anulacion_no_exige_correo()
    {
        await using var harness = await Harness.StartAsync();
        (await harness.RunAsync(Samples.SentBy(Sender))).Should().BeOfType<OrderAccepted>();

        var cancel = Samples.Sent(new JsonObject { ["cliente"] = new JsonObject { ["ruc"] = "20100412447" } }, OrderAction.Cancel);

        cancel.SenderEmail.Should().BeNull("sale del envío guardado, que no lo lleva");
        (await harness.RunAsync(cancel)).Should().BeOfType<OrderAccepted>();
    }

    private static void Note(List<string> lines, ReadOnlySpan<KeyValuePair<string, object?>> measured)
    {
        var line = string.Join('|', measured.ToArray().Select(tag => $"{tag.Key}={tag.Value}"));
        lock (lines)
        {
            lines.Add(line);
        }
    }

    [Fact]
    public async Task El_correo_no_sale_en_registros_trazas_metricas_ni_en_los_desenlaces()
    {
        var tags = new List<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                lock (tags)
                {
                    tags.Add(string.Join('|', activity.TagObjects.Concat(activity.Baggage.Select(b => new KeyValuePair<string, object?>(b.Key, b.Value)))
                        .Concat(activity.Events.SelectMany(e => e.Tags)).Select(tag => $"{tag.Key}={tag.Value}")) + activity.DisplayName + activity.StatusDescription);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        using var meters = new MeterListener { InstrumentPublished = (instrument, self) => self.EnableMeasurementEvents(instrument) };
#pragma warning disable S107 // La firma del callback de MeterListener tiene cuatro parámetros.
        meters.SetMeasurementEventCallback<long>((_, _, measured, _) => Note(tags, measured));
        meters.SetMeasurementEventCallback<int>((_, _, measured, _) => Note(tags, measured));
        meters.SetMeasurementEventCallback<double>((_, _, measured, _) => Note(tags, measured));
#pragma warning restore S107
        meters.Start();
        await using var harness = await Harness.StartAsync();
        var outcomes = new List<string>();
        foreach (var erp in new[] { "SIM-ACC-001", "SIM-REJECT-1", "SIM-500-1", "SIM-GARBAGE-1", "SIM-NONUM-1" })
        {
            foreach (var sender in new[] { Sender, "maria.quispe@@unimar.example" })
            {
                try
                {
                    outcomes.Add((await harness.RunAsync(Samples.SentBy(sender, erp: erp))).ToString()!);
                }
                catch (Exception error)
                {
                    outcomes.Add(error.ToString());
                }
            }
        }

        JsonNode.Parse(harness.Simulator.State.LastBodyOf("SIM-ACC-001")!)!["contactoMail"]!.GetValue<string>().Should().Be(Sender);
        string[] everything;
        lock (tags)
        {
            everything = [.. tags, .. harness.Logs.Lines, .. outcomes];
        }

        tags.Should().NotBeEmpty();
        everything.Should().NotContain(line => line.Contains("maria.quispe", StringComparison.OrdinalIgnoreCase), "el correo es un dato personal (S-34)");
    }
}
