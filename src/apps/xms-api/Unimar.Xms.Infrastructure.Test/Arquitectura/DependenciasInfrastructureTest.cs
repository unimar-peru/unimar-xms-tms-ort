using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace Unimar.Xms.Infrastructure.Test.Arquitectura;

public sealed class DependenciasInfrastructureTest
{
    [Fact]
    public void Infrastructure_no_depende_de_Presentation()
    {
        var referencias = InfrastructureAssembly.Reference
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty);

        referencias.Should().NotContain(nombre => nombre.StartsWith("Unimar.Xms.Presentation", StringComparison.Ordinal));
    }

    [Fact]
    public void Todo_tipo_publico_de_Infrastructure_vive_bajo_el_espacio_de_nombres_Unimar_Xms_Infrastructure()
    {
        var fuera = InfrastructureAssembly.Reference
            .GetExportedTypes()
            .Where(t => t.Namespace is null || !t.Namespace.StartsWith("Unimar.Xms.Infrastructure", StringComparison.Ordinal));

        fuera.Should().BeEmpty();
    }

    [Fact]
    public void AddXmsInfrastructure_devuelve_la_misma_coleccion_para_encadenar()
    {
        var services = new ServiceCollection();

        services.AddXmsInfrastructure(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()).Should().BeSameAs(services);
    }
}
