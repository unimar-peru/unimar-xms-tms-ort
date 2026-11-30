using FluentAssertions;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Test.Adapters;

public sealed class AdapterNamingTest
{
    [Theory]
    [InlineData("LGW-ORT-06", "xms-lgw-ort-06", "dlq.xms-lgw-ort-06")]
    [InlineData("ECO-TST-00", "xms-eco-tst-00", "dlq.xms-eco-tst-00")]
    public void El_grupo_y_la_DLQ_nacen_del_codigo(string code, string group, string dlq)
    {
        var parsed = AdapterCode.Parse(code);

        AdapterNaming.ConsumerGroup(parsed).Should().Be(group);
        AdapterNaming.DeadLetterTopic(parsed).Should().Be(dlq);
    }

    [Theory]
    [InlineData("xms-lgw-ort-06", "LGW-ORT-06")]
    [InlineData("xms-eco-tst-00", "ECO-TST-00")]
    public void El_codigo_se_recupera_del_grupo(string group, string code)
    {
        AdapterNaming.CodeOfGroup(group).Value.ToString().Should().Be(code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("sil-resultado-entrega-orden")]
    [InlineData("xms-no-es-un-codigo")]
    [InlineData("xms-")]
    public void Un_grupo_que_no_deriva_de_un_adaptador_se_rechaza(string? group)
    {
        AdapterNaming.CodeOfGroup(group).Error.Should().Be(AdapterNaming.NotAnAdapterGroup);
    }

    [Fact]
    public void Ida_y_vuelta_para_todo_el_catalogo()
    {
        foreach (var registration in AdapterCatalog.Registrations)
        {
            var group = AdapterNaming.ConsumerGroup(registration.Code);

            AdapterNaming.CodeOfGroup(group).Value.Should().Be(registration.Code);
        }
    }

    [Fact]
    public void El_recurso_del_candado_de_lider_deriva_del_codigo()
    {
        AdapterNaming.LeaderResource(AdapterCode.Parse("LGW-ORT-06")).Should().Be("xms:leader:LGW-ORT-06");
        AdapterNaming.LeaderResource(AdapterCode.Parse("ECO-TST-00")).Should().Be("xms:leader:ECO-TST-00");
    }
}
