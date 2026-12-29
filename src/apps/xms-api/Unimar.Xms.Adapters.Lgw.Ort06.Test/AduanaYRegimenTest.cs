using System.Text.Json.Nodes;
using FluentAssertions;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>
/// La aduana (<c>dato01</c>) sale del puerto de embarque y el régimen (<c>dato02</c>) del tipo de operación, con los mapas de la
/// configuración: SIL no los envía. Se prueba desde la foto de SIL hasta el cuerpo de ORT-06.
/// </summary>
public sealed class AduanaYRegimenTest
{
    private static async Task<Result<JsonObject?>> ExtraAsync(JsonObject data, Ort06Options options)
    {
        var validated = new Ort06Validator(options).Validate(Samples.Sent(data));
        if (validated.IsFailure)
        {
            return Result<JsonObject?>.Failure(validated.Error);
        }

        var homologated = await Samples.Homologator(Samples.Catalog(), options).HomologateAsync(validated.Value, TestContext.Current.CancellationToken);
        var body = JsonNode.Parse(Ort06Translator.Default.Translate(homologated.Value).Value.Body)!;
        return Result<JsonObject?>.Success(body["datosAdicionales"]?.AsObject());
    }

    private static JsonObject From(string? port) => Samples.Mutate(d => d["maritimo"]!["pol"] = port);

    [Theory]
    [InlineData("PEPAI", "046")]
    [InlineData("PECLL", "118")]
    public async Task Una_exportacion_de_SIL_lleva_los_17_datos_con_la_aduana_del_puerto_de_embarque_y_vacio_lo_que_SIL_no_envia(string port, string office)
    {
        var extra = await ExtraAsync(From(port), Samples.Options());

        // De la foto de SIL no salen la temperatura ni las demás condiciones reefer (dato10 a dato15), y el peso siempre es estimado.
        extra.Value!.ToDictionary(pair => pair.Key, pair => pair.Value!.GetValue<string>()).Should().Equal(new Dictionary<string, string>
        {
            ["dato01"] = office, ["dato02"] = "40", ["dato03"] = "FX123A", ["dato04"] = "2026-12-04T00:00", ["dato05"] = "2026-12-02T17:00", ["dato06"] = port,
            ["dato07"] = "NLRTM", ["dato08"] = "MSC", ["dato09"] = "MSC ANNA", ["dato10"] = "", ["dato11"] = "", ["dato12"] = "", ["dato13"] = "", ["dato14"] = "",
            ["dato15"] = "", ["dato16"] = "Sí", ["dato17"] = "Sí",
        });
    }

    [Fact]
    public async Task Un_expediente_de_la_sede_Callao_que_embarca_por_Paita_lleva_la_aduana_de_Paita()
    {
        var data = From("PEPAI");
        data["centroCosto"]!.GetValue<string>().Should().Be("CALLAO");

        (await ExtraAsync(data, Samples.Options())).Value!["dato01"]!.GetValue<string>().Should().Be("046", "manda el puerto de embarque, no la sede");
    }

    [Theory]
    [InlineData(" pepai ")]
    [InlineData("PEPAI-DT01")]
    public async Task El_puerto_se_busca_sin_distinguir_mayusculas_y_un_lugar_propio_usa_la_aduana_de_su_puerto(string port)
    {
        (await ExtraAsync(From(port), Samples.Options())).Value!["dato01"]!.GetValue<string>().Should().Be("046");
    }

    [Fact]
    public async Task Un_lugar_propio_con_su_entrada_usa_la_suya_y_no_la_de_su_puerto()
    {
        var options = Samples.Options(o => o.CustomsOffices["PECLL-DT01"] = "999");

        (await ExtraAsync(From("PECLL-DT01"), options)).Value!["dato01"]!.GetValue<string>().Should().Be("999");
        (await ExtraAsync(From("PECLL"), options)).Value!["dato01"]!.GetValue<string>().Should().Be("118");
    }

    [Fact]
    public async Task Un_puerto_sin_aduana_configurada_se_rechaza_antes_de_llamar_a_LOGAWARE_nombrando_el_puerto()
    {
        var error = (await ExtraAsync(From("PEMRI"), Samples.Options())).Error;

        error.Code.Should().Be("ort06.customs.office.missing");
        error.Message.Should().Contain("PEMRI");
        error.Field.Should().Be("maritimo.pol");
    }

    [Fact]
    public async Task Una_operacion_sin_regimen_configurado_se_rechaza_antes_de_llamar_a_LOGAWARE()
    {
        var options = Samples.Options(o =>
        {
            o.CustomsRegimes.Clear();
            o.CustomsRegimes["OTRA"] = "10";
        });

        var error = (await ExtraAsync(From("PEPAI"), options)).Error;

        error.Code.Should().Be("ort06.customs.regime.missing");
        error.Message.Should().Contain("EXPO");
    }

    [Fact]
    public async Task Un_puerto_sin_aduana_no_rechaza_la_orden_si_la_aduana_no_se_envia()
    {
        var extra = await ExtraAsync(From("PEMRI"), Samples.Options(o => o.AdditionalData = ["dato02"]));

        extra.Value!.ToJsonString().Should().Be("""{"dato02":"40"}""");
    }
}
