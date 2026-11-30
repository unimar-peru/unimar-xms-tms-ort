using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Test.Support;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Test.Adapters;

public sealed class AdapterRuntimeTest
{
    private static readonly IServiceProvider Services = new ServiceCollection().BuildServiceProvider();

    private static AdapterRuntime Runtime(params IAdapterModule[] modules) =>
        new(new AdapterRegistry(AdapterCatalog.Registrations), modules, Services);

    private static TestModule Module(AdapterCode code) => new(code, Samples.Components());

    [Fact]
    public void Un_modulo_con_fila_en_el_registro_se_resuelve_por_su_codigo()
    {
        var runtime = Runtime(Module(AdapterCatalog.EchoTest));

        var binding = runtime.Resolve(AdapterCatalog.EchoTest);

        binding.IsSuccess.Should().BeTrue();
        binding.Value.Registration.Code.Should().Be(AdapterCatalog.EchoTest);
        runtime.Codes.Should().ContainSingle();
    }

    [Fact]
    public void Un_codigo_sin_modulo_no_se_resuelve()
    {
        Runtime().Resolve(AdapterCatalog.EchoTest).Error.Should().Be(AdapterRuntime.NoModule);
    }

    [Fact]
    public void Un_modulo_sin_fila_en_el_registro_hace_fallar_el_arranque()
    {
        var sinFila = AdapterCode.Parse("ZZZ-TST-99");

        FluentActions.Invoking(() => Runtime(Module(sinFila)))
            .Should().Throw<InvalidOperationException>().WithMessage("*ZZZ-TST-99*registro*");
    }

    [Fact]
    public void Dos_modulos_con_el_mismo_codigo_hacen_fallar_el_arranque()
    {
        FluentActions.Invoking(() => Runtime(Module(AdapterCatalog.EchoTest), Module(AdapterCatalog.EchoTest)))
            .Should().Throw<InvalidOperationException>().WithMessage("*mismo código*");
    }

    [Fact]
    public void El_host_exige_modulo_para_cada_adaptador_encendido()
    {
        var settings = new AdapterSettingsCatalog(new XmsOptions
        {
            Adapters = { ["LGW-ORT-06"] = new AdapterSettings { Enabled = true } },
        });

        FluentActions.Invoking(() => Runtime(Module(AdapterCatalog.EchoTest)).RequireEnabled(settings))
            .Should().Throw<InvalidOperationException>().WithMessage("*LGW-ORT-06*");
    }

    [Fact]
    public void Solo_se_devuelven_los_adaptadores_encendidos()
    {
        var settings = new AdapterSettingsCatalog(new XmsOptions
        {
            Adapters = { ["ECO-TST-00"] = new AdapterSettings { Enabled = true }, ["LGW-ORT-06"] = new AdapterSettings { Enabled = false } },
        });

        var enabled = Runtime(Module(AdapterCatalog.EchoTest)).RequireEnabled(settings);

        enabled.Should().ContainSingle().Which.Registration.Code.Should().Be(AdapterCatalog.EchoTest);
    }

    [Fact]
    public void Un_adaptador_apagado_sin_modulo_no_estorba()
    {
        var settings = new AdapterSettingsCatalog(new XmsOptions { Adapters = { ["LGW-ORT-06"] = new AdapterSettings() } });

        Runtime().RequireEnabled(settings).Should().BeEmpty();
    }
}
