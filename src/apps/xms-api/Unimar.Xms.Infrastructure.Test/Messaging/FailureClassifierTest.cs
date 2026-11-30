using FluentAssertions;
using Unimar.Shells.Net.Messaging;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Infrastructure.Messaging;

namespace Unimar.Xms.Infrastructure.Test.Messaging;

public sealed class FailureClassifierTest
{
    private static readonly AdapterCode Eco = AdapterCode.Parse("ECO-TST-00");
    private readonly XmsFailureClassifier _classifier = new([]);

    [Fact]
    public void Lo_permanente_va_directo_a_la_DLQ()
    {
        _classifier.Classify(new PermanentOrderException("mal formado")).Should().Be(MessageFailureKind.Permanent);
    }

    [Fact]
    public void La_indisponibilidad_del_tercero_y_el_circuito_abierto_son_infraestructura()
    {
        _classifier.Classify(new ProviderUnavailableException(Eco)).Should().Be(MessageFailureKind.Infrastructure);
        _classifier.Classify(new CircuitOpenException(Eco.Value)).Should().Be(MessageFailureKind.Infrastructure);
    }

    [Fact]
    public void La_causa_interna_cuenta()
    {
        var wrapped = new InvalidOperationException("envoltorio", new ProviderUnavailableException(Eco));

        _classifier.Classify(wrapped).Should().Be(MessageFailureKind.Infrastructure);
    }

    [Fact]
    public void Un_fallo_cualquiera_es_de_la_orden_y_se_reintenta_en_sitio()
    {
        _classifier.Classify(new InvalidOperationException("boom")).Should().Be(MessageFailureKind.Message);
    }

    [Fact]
    public void Un_corte_de_red_o_un_tiempo_agotado_son_infraestructura_por_el_clasificador_del_bloque()
    {
        _classifier.Classify(new TimeoutException()).Should().Be(MessageFailureKind.Infrastructure);
    }

    [Fact]
    public void Lo_permanente_gana_a_lo_demas_si_esta_en_la_cadena()
    {
        _classifier.Classify(new AggregateException(new TimeoutException(), new PermanentOrderException("x"))).Should().Be(MessageFailureKind.Permanent);
    }
}
