using FluentAssertions;
using Unimar.Xms.Application.Adapters;

namespace Unimar.Xms.Application.Test.Adapters;

/// <summary>G-038: la retención por omisión es de 90 días con una purga diaria, y una configuración incoherente se dice.</summary>
public sealed class RetentionSettingsTest
{
    [Fact]
    public void Por_omision_conserva_90_dias_y_purga_una_vez_al_dia()
    {
        var retention = new XmsOptions().Retention;

        retention.Enabled.Should().BeTrue();
        retention.MaxAge.Should().Be(TimeSpan.FromDays(90));
        retention.Period.Should().Be(TimeSpan.FromDays(1));
        retention.Problem().Should().BeNull();
    }

    [Fact]
    public void Una_antiguedad_de_menos_de_un_dia_o_un_periodo_de_menos_de_un_minuto_es_un_problema()
    {
        new RetentionSettings { MaxAge = TimeSpan.FromHours(1) }.Problem().Should().Contain("MaxAge");
        new RetentionSettings { Period = TimeSpan.FromSeconds(5) }.Problem().Should().Contain("Period");
    }
}
