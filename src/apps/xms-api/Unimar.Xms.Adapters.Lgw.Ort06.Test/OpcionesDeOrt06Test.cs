using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Test;

/// <summary>H-03: las opciones propias de ORT-06 fallan al armar la conexión, con la clave, y no en la primera orden.</summary>
public sealed class OpcionesDeOrt06Test
{
    private static Ort06Options Valid(Action<Ort06Options>? change = null)
    {
        var options = Samples.Options();
        options.BaseUrl = "https://logaware.example.com/test-api";
        options.LoginUrl = "https://login.example.com/lms-mobile/api/LoginWebAPI";
        options.Credentials = new LogawareCredentials { UsernameRef = "env:U", PasswordRef = "env:P", CompanyCodeRef = "env:C" };
        change?.Invoke(options);
        return options;
    }

    public static TheoryData<string, Action<Ort06Options>> Invalid => new()
    {
        { "WindowTolerance", o => o.WindowTolerance = TimeSpan.Zero },
        { "WindowTolerance", o => o.WindowTolerance = TimeSpan.FromMinutes(-1) },
        { "WindowTolerance", o => o.WindowTolerance = TimeSpan.FromDays(2) },
        { "Defaults:Priority", o => o.Defaults.Priority = "URGENTE" },
        { "Defaults:Priority", o => o.Defaults.Priority = "" },
        { "Defaults:CargoValue", o => o.Defaults.CargoValue = 0.99m },
        { "Defaults:CargoValue", o => o.Defaults.CargoValue = 1_000_000_000m },
        { "ContainerSpecs:BAD", o => o.ContainerSpecs["BAD"] = new ContainerSpec { NominalVolumeM3 = 0 } },
        { "ContainerSpecs:BAD", o => o.ContainerSpecs["BAD"] = new ContainerSpec { NominalVolumeM3 = -1m } },
        { "ContainerSpecs:BAD", o => o.ContainerSpecs["BAD"] = new ContainerSpec { NominalVolumeM3 = 1_000_000m } },
        { "ContainerSpecs:BAD", o => o.ContainerSpecs["BAD"] = new ContainerSpec { NominalVolumeM3 = 10m, EstimatedWeightKg = 0m } },
        { "ContainerSpecs:BAD", o => o.ContainerSpecs["BAD"] = new ContainerSpec { NominalVolumeM3 = 10m, EstimatedWeightKg = 10_000_000_000m } },
        { "ContainerSpecs:BAD: EmptyWeightKg", o => o.ContainerSpecs["BAD"] = new ContainerSpec { NominalVolumeM3 = 10m, EmptyWeightKg = 0m } },
        { "ContainerSpecs:BAD: EmptyWeightKg", o => o.ContainerSpecs["BAD"] = new ContainerSpec { NominalVolumeM3 = 10m, EmptyWeightKg = 10_000_000_000m } },
        { "ContainerSpecs:BAD", o => o.ContainerSpecs["BAD"] = null! },
        { "AdditionalData: «dato20»", o => o.AdditionalData = ["dato01", "dato20"] },
        { "AdditionalData: «naviera»", o => o.AdditionalData = ["naviera"] },
        { "CustomsOffices:PEMRI", o => o.CustomsOffices["PEMRI"] = "46" },
        { "CustomsOffices:PEMRI", o => o.CustomsOffices["PEMRI"] = "0046" },
        { "CustomsOffices:PEMRI", o => o.CustomsOffices["PEMRI"] = "O46" },
        { "CustomsOffices:PEMRI", o => o.CustomsOffices["PEMRI"] = null! },
        { "CustomsOffices está vacío", o => o.CustomsOffices.Clear() },
        { "CustomsRegimes:IMPO", o => o.CustomsRegimes["IMPO"] = "" },
        { "CustomsRegimes:IMPO", o => o.CustomsRegimes["IMPO"] = "diez" },
        { "CustomsRegimes está vacío", o => o.CustomsRegimes.Clear() },
    };

    [Fact]
    public void Una_configuracion_completa_es_valida()
    {
        Valid().Problems().Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Cada_regla_invalida_se_reporta_con_la_clave_afectada(string key, Action<Ort06Options> invalidate)
    {
        var problems = Valid(invalidate).Problems();

        problems.Should().ContainSingle().Which.Should().Contain(key);
    }

    [Fact]
    public void Los_extremos_validos_de_las_opciones_se_aceptan()
    {
        var options = Valid(o =>
        {
            o.WindowTolerance = TimeSpan.FromDays(1);
            o.Defaults.Priority = "media";
            o.Defaults.CargoValue = 999_999_999.99m;
            o.ContainerSpecs["EDGE"] = new ContainerSpec { NominalVolumeM3 = 999_999.99m, EstimatedWeightKg = 9_999_999_999.99m, EmptyWeightKg = 9_999_999_999.99m };
        });

        options.Problems().Should().BeEmpty();
    }

    [Fact]
    public void Sin_enviar_la_aduana_ni_el_regimen_sus_mapas_pueden_estar_vacios()
    {
        var options = Valid(o =>
        {
            o.AdditionalData = ["dato03"];
            o.CustomsOffices.Clear();
            o.CustomsRegimes.Clear();
        });

        options.Problems().Should().BeEmpty();
    }

    [Fact]
    public void Las_reglas_comunes_de_LOGAWARE_tambien_se_aplican_a_ORT_06()
    {
        var options = Valid(o => o.BaseUrl = "http://logaware.example.com");

        options.Problems().Should().ContainSingle().Which.Should().Contain("BaseUrl");
    }

    [Fact]
    public void Armar_la_conexion_con_opciones_invalidas_falla_con_la_clave_sin_esperar_a_la_primera_orden()
    {
        var options = Valid(o => o.Defaults.Priority = "URGENTE");
        var runtime = new LogawareRuntime(Samples.Adapter, options, TimeSpan.FromSeconds(5));

        using var provider = new ServiceCollection().AddLogawareSession(Samples.Adapter, options).BuildServiceProvider();

        FluentActions.Invoking(() => LogawareConnection.Create(runtime, provider))
            .Should().Throw<InvalidOperationException>().WithMessage("*LGW-ORT-06*Defaults:Priority*");
    }
}
