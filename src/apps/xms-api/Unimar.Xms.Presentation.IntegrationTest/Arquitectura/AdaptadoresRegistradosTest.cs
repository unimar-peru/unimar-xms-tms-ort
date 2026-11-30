using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Presentation.IntegrationTest.Support;

namespace Unimar.Xms.Presentation.IntegrationTest.Arquitectura;

/// <summary>
/// Regla 1 del catálogo: un adaptador nuevo se registra ANTES de crear su proyecto. Esta prueba falla si un proyecto
/// <c>Unimar.Xms.Adapters.*</c> declara un código que el registro no tiene, o un nombre que no sigue la convención.
/// </summary>
public sealed class AdaptadoresRegistradosTest
{
    [Theory]
    [InlineData("Unimar.Xms.Adapters.Lgw.Ort06", "LGW-ORT-06")]
    [InlineData("Unimar.Xms.Adapters.Eco.Tst00", "ECO-TST-00")]
    [InlineData("Unimar.Xms.Adapters.Lgw.Cli01", "LGW-CLI-01")]
    public void El_nombre_del_proyecto_declara_el_codigo_del_adaptador(string project, string code)
    {
        AdapterProjectConvention.IsAdapterProject(project).Should().BeTrue();
        AdapterProjectConvention.CodeOf(project).Value.ToString().Should().Be(code);
    }

    [Theory]
    [InlineData("Unimar.Xms.Adapters.Common")]
    [InlineData("Unimar.Xms.Adapters.Lgw")]
    [InlineData("Unimar.Xms.Adapters.Lgw.Test")]
    [InlineData("Unimar.Xms.Adapters.Common.Test")]
    [InlineData("Unimar.Xms.Adapters.Lgw.Ort06.Test")]
    [InlineData("Unimar.Xms.Simulators.Logaware")]
    [InlineData("Unimar.Xms.Domain")]
    public void Las_piezas_comunes_y_las_capas_no_son_adaptadores(string project)
    {
        AdapterProjectConvention.IsAdapterProject(project).Should().BeFalse();
    }

    [Theory]
    [InlineData("Unimar.Xms.Adapters.Lgw.Ort6")]
    [InlineData("Unimar.Xms.Adapters.Lgw.Ort006")]
    [InlineData("Unimar.Xms.Adapters.Lgw.Ort")]
    public void Un_nombre_de_adaptador_fuera_de_convencion_no_produce_codigo(string project)
    {
        AdapterProjectConvention.IsAdapterProject(project).Should().BeTrue();
        AdapterProjectConvention.CodeOf(project).IsFailure.Should().BeTrue();
    }

    [Fact]
    public void Todo_proyecto_de_adaptador_de_la_solucion_tiene_su_codigo_registrado()
    {
        var registry = new AdapterRegistry(AdapterCatalog.Registrations);
        var projects = SolutionLayout.Projects().Select(p => p.Name).Where(AdapterProjectConvention.IsAdapterProject).ToList();

        foreach (var project in projects)
        {
            var code = AdapterProjectConvention.CodeOf(project);
            code.IsSuccess.Should().BeTrue("{0} debe seguir la convención del catálogo", project);
            registry.Require(code.Value).IsSuccess.Should().BeTrue("{0} declara un código sin fila en el registro", project);
        }
    }

    [Fact]
    public void El_adaptador_de_eco_esta_registrado_y_su_proyecto_declara_el_mismo_codigo()
    {
        new AdapterRegistry(AdapterCatalog.Registrations).Require(AdapterCatalog.EchoTest).IsSuccess.Should().BeTrue();
        AdapterProjectConvention.CodeOf("Unimar.Xms.Adapters.Eco.Tst00").Value.Should().Be(AdapterCatalog.EchoTest);
    }

    [Fact]
    public void Todo_modulo_de_adaptador_del_host_tiene_fila_en_el_registro_y_codigo_unico()
    {
        var modules = typeof(Program).Assembly.GetReferencedAssemblies()
            .Where(a => a.Name!.StartsWith("Unimar.Xms.Adapters.", StringComparison.Ordinal))
            .Select(System.Reflection.Assembly.Load)
            .SelectMany(a => a.GetTypes())
            .Where(t => !t.IsAbstract && typeof(IAdapterModule).IsAssignableFrom(t))
            .Select(t => ((IAdapterModule)Activator.CreateInstance(t)!).Code)
            .ToList();
        var registry = new AdapterRegistry(AdapterCatalog.Registrations);

        modules.Should().OnlyHaveUniqueItems();
        modules.Should().OnlyContain(code => registry.Require(code).IsSuccess);
    }

    [Fact]
    public void El_grupo_de_consumo_y_la_DLQ_de_cada_adaptador_registrado_siguen_la_convencion_de_ADR_0249()
    {
        foreach (var registration in AdapterCatalog.Registrations)
        {
            var group = AdapterNaming.ConsumerGroup(registration.Code);

            Unimar.Shells.Net.Messaging.Kafka.KafkaNaming.IsGroup(group).Should().BeTrue("{0} es un grupo válido", group);
            AdapterNaming.DeadLetterTopic(registration.Code).Should().Be("dlq." + group);
        }
    }

    [Fact]
    public void LGW_ORT_06_esta_registrado_y_su_proyecto_declara_el_mismo_codigo()
    {
        new AdapterRegistry(AdapterCatalog.Registrations).Require(AdapterCatalog.LogawareOrt06).IsSuccess.Should().BeTrue();
        AdapterProjectConvention.CodeOf("Unimar.Xms.Adapters.Lgw.Ort06").Value.Should().Be(AdapterCatalog.LogawareOrt06);
    }

    [Fact]
    public void El_host_registra_los_modulos_de_eco_y_de_LOGAWARE_y_ambos_estan_apagados_por_omision()
    {
        using var factory = new Support.XmsApiFactory();
        var runtime = factory.Services.GetRequiredService<AdapterRuntime>();
        var settings = factory.Services.GetRequiredService<AdapterSettingsCatalog>();

        runtime.Codes.Should().Contain([AdapterCatalog.EchoTest, AdapterCatalog.LogawareOrt06]);
        settings.Enabled().Should().BeEmpty("un adaptador solo trabaja si el entorno lo enciende");
    }
}
