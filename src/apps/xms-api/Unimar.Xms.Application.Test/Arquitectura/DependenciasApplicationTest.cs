using FluentAssertions;

namespace Unimar.Xms.Application.Test.Arquitectura;

public sealed class DependenciasApplicationTest
{
    [Theory]
    [InlineData("Unimar.Xms.Infrastructure")]
    [InlineData("Unimar.Xms.Presentation")]
    [InlineData("Microsoft.EntityFrameworkCore")]
    [InlineData("Microsoft.AspNetCore")]
    [InlineData("Confluent.Kafka")]
    public void Application_no_depende_de_capas_externas_ni_de_tecnologia(string prohibido)
    {
        var referencias = ApplicationAssembly.Reference
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty);

        referencias.Should().NotContain(nombre => nombre.StartsWith(prohibido, StringComparison.Ordinal));
    }

    [Fact]
    public void Todo_tipo_publico_de_Application_vive_bajo_el_espacio_de_nombres_Unimar_Xms_Application()
    {
        var fuera = ApplicationAssembly.Reference
            .GetExportedTypes()
            .Where(t => t.Namespace is null || !t.Namespace.StartsWith("Unimar.Xms.Application", StringComparison.Ordinal));

        fuera.Should().BeEmpty();
    }
}
