using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Input;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>H-01: las citas son instantes con zona; un texto sin offset o solo con fecha se rechaza y nunca se lee en la zona local.</summary>
public sealed class CitasConZonaTest
{
    private static readonly Ort06Validator Validator = new(Samples.Options());

    private static void Put(JsonObject data, string path, string value)
    {
        var parts = path.Split('.');
        var node = data;
        foreach (var part in parts[..^1])
        {
            node = node[part]!.AsObject();
        }

        node[parts[^1]] = value;
    }

    [Theory]
    [InlineData("citas.cutOff", "2026-11-20T10:00:00")]
    [InlineData("citas.cutOff", "2026-11-20")]
    [InlineData("citas.retiroVacio.inicio", "2026-11-20T10:00:00")]
    [InlineData("citas.llenado.fin", "2026-11-20")]
    [InlineData("citas.ingresoPuerto.inicio", "2026-11-20T10:00:00+0500")]
    [InlineData("maritimo.etd", "2026-11-20T10:00:00")]
    [InlineData("maritimo.etd", "2026-11-20")]
    public void Una_cita_sin_offset_o_solo_con_fecha_se_rechaza_con_su_campo(string field, string text)
    {
        var data = Samples.Mutate(d => Put(d, field, text));

        var error = Validator.ValidateModel(Samples.Request(data)).Error;

        error.Code.Should().Be(Ort06OrderDataReader.AppointmentOffsetCode);
        error.Field.Should().Be(field);
        error.Message.Should().NotContain(text).And.Contain(field);
    }

    [Theory]
    [InlineData("citas.cutOff", "2026-12-02T22:00:00Z", 0)]
    [InlineData("citas.cutOff", "2026-12-02T17:00:00-05:00", -5)]
    [InlineData("citas.cutOff", "2026-12-03T03:00:00+05:00", 5)]
    [InlineData("citas.llenado.fin", "2026-12-01T20:30:00+00:00", 0)]
    [InlineData("citas.cutOff", "2026-12-02T22:00:00.1234567Z", 0)]
    [InlineData("citas.cutOff", "2026-12-02T17:00-05:00", -5)]
    public void Una_cita_con_offset_se_lee_con_ese_offset_y_no_con_el_de_la_zona_local(string field, string text, int hours)
    {
        var data = Samples.Mutate(d => Put(d, field, text));

        var read = Ort06OrderDataReader.Read(Samples.Request(data));

        read.IsSuccess.Should().BeTrue();
        var instant = field == "citas.cutOff" ? read.Value.Appointments!.CutOff : read.Value.Appointments!.Filling!.End;
        instant!.Value.Offset.Should().Be(TimeSpan.FromHours(hours));
        instant.Value.UtcDateTime.Should().Be(DateTimeOffset.Parse(text, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime);
    }

    [Fact]
    public void Una_cita_nula_o_ausente_sigue_siendo_opcional()
    {
        var data = Samples.Mutate(d => d["citas"]!["cutOff"] = null);

        Ort06OrderDataReader.Read(Samples.Request(data)).Value.Appointments!.CutOff.Should().BeNull();
    }

    [Fact]
    public void Una_cita_que_no_es_texto_o_no_es_un_instante_es_ilegible()
    {
        var number = Samples.Mutate(d => d["citas"]!["cutOff"] = 1790553600);
        var garbage = Samples.Mutate(d => Put(d, "citas.cutOff", "mañana por la tardeZ"));
        var timeOnly = Samples.Mutate(d => Put(d, "citas.cutOff", "10:00-05:00"));

        Ort06OrderDataReader.Read(Samples.Request(number)).Error.Code.Should().Be(Ort06OrderDataReader.Unreadable.Code);
        Ort06OrderDataReader.Read(Samples.Request(garbage)).Error.Code.Should().Be(Ort06OrderDataReader.Unreadable.Code);
        Ort06OrderDataReader.Read(Samples.Request(timeOnly)).Error.Code.Should().Be(Ort06OrderDataReader.Unreadable.Code);
    }
}
