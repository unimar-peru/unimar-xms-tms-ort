using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Unimar.Xms.Presentation.IntegrationTest.Support;

namespace Unimar.Xms.Presentation.IntegrationTest.Observabilidad;

public sealed class IdentidadTelemetriaTest(XmsApiFactory factory) : IClassFixture<XmsApiFactory>
{
    [Fact]
    public void La_traza_se_emite_como_el_servicio_xms_acl_del_sistema_xms()
    {
        var atributos = factory.Services.GetRequiredService<TracerProvider>()
            .GetResource().Attributes.ToDictionary(a => a.Key, a => a.Value);

        atributos["service.name"].Should().Be("xms-acl");
        atributos["service.namespace"].Should().Be("xms");
    }
}
