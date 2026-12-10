using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Test.Adapters;

public sealed class AdapterCatalogTest
{
    [Fact]
    public void El_catalogo_registra_LGW_ORT_06_como_adaptador_de_salida_por_evento_en_construccion()
    {
        var row = AdapterCatalog.Registrations.Should().ContainSingle(r => r.Code.ToString() == "LGW-ORT-06").Subject;

        row.Direction.Should().Be(AdapterDirection.Outbound);
        row.Mode.Should().Be(AdapterMode.ByEvent);
        row.Status.Should().Be(AdapterStatus.InConstruction);
        row.Prd.Should().Be("PRD-XMS-001");
    }

    [Fact]
    public void Las_llamadas_internas_del_proveedor_no_son_adaptadores_registrados()
    {
        var codes = AdapterCatalog.Registrations.Select(r => r.Code.ToString());

        codes.Should().NotContain(["LGW-LO-01", "LGW-CLI-01", "LGW-PRO-01"]);
    }

    [Fact]
    public void AddXmsApplication_registra_el_puerto_con_el_catalogo_y_filtra_por_prefijo()
    {
        using var provider = new ServiceCollection().AddXmsApplication().BuildServiceProvider();

        var registry = provider.GetRequiredService<IAdapterRegistry>();

        registry.Require(AdapterCatalog.LogawareOrt06).IsSuccess.Should().BeTrue();
        registry.Find(AdapterSelector.Create("LGW").Value).Should().ContainSingle();
        provider.GetRequiredService<IAdapterRegistry>().Should().BeSameAs(registry);
    }
}
