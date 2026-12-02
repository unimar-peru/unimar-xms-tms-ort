using FluentAssertions;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Domain.Test.Correlation;

public sealed class OrderCorrelationTest
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 17, 10, 0, 0, TimeSpan.Zero);
    private static readonly TransactionId Tx1 = TransactionId.Create("TX-2026-AAAAAAAA").Value;
    private static readonly TransactionId Tx2 = TransactionId.Create("TX-2026-BBBBBBBB").Value;

    private static OrderReceipt Receipt(long version, TransactionId tx, string? erp = null) => new(
        AdapterCode.Parse("ECO-TST-00"),
        OrderId.Create("ORD-1").Value,
        OrderVersion.Create(version).Value,
        tx,
        erp is null ? null : ErpCodigo.Create(erp).Value);

    [Fact]
    public void Abrir_deja_la_primera_version_recibida_sin_resultado()
    {
        var correlation = OrderCorrelation.Open(Receipt(1, Tx1, "ERP-1"), T0);

        correlation.Status.Should().Be(CorrelationStatus.Received);
        correlation.LastVersion.Value.Should().Be(1);
        correlation.TransactionId.Should().Be(Tx1);
        correlation.ErpCodigo!.Value.Should().Be("ERP-1");
        correlation.OrtNumber.Should().BeNull();
        correlation.CreatedAt.Should().Be(T0);
        correlation.Adapter.ToString().Should().Be("ECO-TST-00");
    }

    [Fact]
    public void Una_version_posterior_se_aplica_y_adopta_el_nuevo_localizador()
    {
        var correlation = OrderCorrelation.Open(Receipt(1, Tx1, "ERP-1"), T0);
        correlation.Accept("ORT-9", T0);

        var verdict = correlation.Receive(Receipt(2, Tx2), T0.AddMinutes(1));

        verdict.Should().Be(VersionVerdict.Newer);
        correlation.LastVersion.Value.Should().Be(2);
        correlation.TransactionId.Should().Be(Tx2);
        correlation.Status.Should().Be(CorrelationStatus.Received);
        correlation.ErpCodigo!.Value.Should().Be("ERP-1", "un mensaje sin erpCodigo no borra el conocido");
        correlation.OrtNumber.Should().Be("ORT-9", "el n.° de ORT sobrevive al reenvío");
        correlation.UpdatedAt.Should().Be(T0.AddMinutes(1));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(1)]
    public void Una_version_igual_o_menor_se_descarta_sin_cambios(long incoming)
    {
        var correlation = OrderCorrelation.Open(Receipt(2, Tx1), T0);
        correlation.Accept("ORT-1", T0);

        var verdict = correlation.Receive(Receipt(incoming, Tx2), T0.AddMinutes(1));

        verdict.Should().Be(VersionVerdict.Stale);
        correlation.LastVersion.Value.Should().Be(2);
        correlation.TransactionId.Should().Be(Tx1);
        correlation.UpdatedAt.Should().Be(T0);
    }

    [Fact]
    public void Una_version_menor_a_la_que_esta_en_curso_se_descarta()
    {
        var correlation = OrderCorrelation.Open(Receipt(2, Tx1), T0);

        correlation.Receive(Receipt(1, Tx2), T0.AddMinutes(1)).Should().Be(VersionVerdict.Stale);

        correlation.LastVersion.Value.Should().Be(2);
    }

    [Fact]
    public void La_misma_version_que_quedo_en_curso_sin_resultado_se_retoma_y_adopta_el_localizador_y_el_erpCodigo()
    {
        var correlation = OrderCorrelation.Open(Receipt(2, Tx1), T0);

        var verdict = correlation.Receive(Receipt(2, Tx2, "ERP-2"), T0.AddMinutes(1));

        verdict.Should().Be(VersionVerdict.Resume);
        correlation.Status.Should().Be(CorrelationStatus.Received);
        correlation.LastVersion.Value.Should().Be(2);
        correlation.TransactionId.Should().Be(Tx2);
        correlation.ErpCodigo!.Value.Should().Be("ERP-2");
        correlation.UpdatedAt.Should().Be(T0.AddMinutes(1));
    }

    [Fact]
    public void Una_version_posterior_a_la_que_esta_en_curso_la_reemplaza()
    {
        var correlation = OrderCorrelation.Open(Receipt(1, Tx1), T0);

        correlation.Receive(Receipt(2, Tx2), T0.AddMinutes(1)).Should().Be(VersionVerdict.Newer);

        correlation.AwaitsResultOf(OrderVersion.Create(1).Value).Should().BeFalse("la versión 1 ya no es la vigente");
        correlation.AwaitsResultOf(OrderVersion.Create(2).Value).Should().BeTrue();
    }

    [Fact]
    public void Solo_la_version_vigente_sin_resultado_espera_su_resultado()
    {
        var correlation = OrderCorrelation.Open(Receipt(1, Tx1), T0);
        var version = OrderVersion.Create(1).Value;

        correlation.AwaitsResultOf(version).Should().BeTrue();
        correlation.Accept("ORT-1", T0);
        correlation.AwaitsResultOf(version).Should().BeFalse("ya tiene resultado");
    }

    [Fact]
    public void Aceptar_guarda_el_numero_de_ORT_y_limpia_el_rechazo()
    {
        var correlation = OrderCorrelation.Open(Receipt(1, Tx1), T0);
        correlation.Reject("X", T0);

        correlation.Accept("ORT-1", T0.AddSeconds(5));

        correlation.Status.Should().Be(CorrelationStatus.Accepted);
        correlation.OrtNumber.Should().Be("ORT-1");
        correlation.RejectionCode.Should().BeNull();
    }

    [Fact]
    public void Rechazar_guarda_el_motivo()
    {
        var correlation = OrderCorrelation.Open(Receipt(1, Tx1), T0);

        correlation.Reject("echo.mode.invalid", T0.AddSeconds(5));

        correlation.Status.Should().Be(CorrelationStatus.Rejected);
        correlation.RejectionCode.Should().Be("echo.mode.invalid");
    }

    [Fact]
    public void Rechazar_sin_codigo_es_un_error_de_programacion()
    {
        var correlation = OrderCorrelation.Open(Receipt(1, Tx1), T0);

        FluentActions.Invoking(() => correlation.Reject("", T0)).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => OrderCorrelation.Open(null!, T0)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => correlation.Receive(null!, T0)).Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Una_aceptacion_sin_numero_cuenta_y_conserva_el_numero_que_ya_habia()
    {
        var correlation = OrderCorrelation.Open(Receipt(1, Tx1), T0);

        correlation.Accept(null, T0);
        correlation.Status.Should().Be(CorrelationStatus.Accepted);
        correlation.OrtNumber.Should().BeNull("B-15: el tercero aceptó sin devolver número");

        correlation.Accept("ORT-7", T0.AddSeconds(1));
        correlation.Accept(" ", T0.AddSeconds(2));

        correlation.OrtNumber.Should().Be("ORT-7", "una aceptación posterior sin número no borra el que se conocía");
    }

    [Fact]
    public void Anular_la_version_aceptada_la_deja_anulada_y_conserva_la_ORT()
    {
        var correlation = OrderCorrelation.Open(Receipt(1, Tx1), T0);
        correlation.Accept("ORT-1", T0);

        var cancelled = correlation.Cancel(OrderVersion.Create(1).Value, T0.AddSeconds(5));

        cancelled.Should().BeTrue();
        correlation.Status.Should().Be(CorrelationStatus.Cancelled, "historia funcional XMS-001 §10.2: Aceptada → Anulada");
        correlation.OrtNumber.Should().Be("ORT-1");
        correlation.UpdatedAt.Should().Be(T0.AddSeconds(5));
    }

    [Fact]
    public void Solo_se_anula_la_version_aceptada_vigente()
    {
        var received = OrderCorrelation.Open(Receipt(1, Tx1), T0);
        received.Cancel(OrderVersion.Create(1).Value, T0).Should().BeFalse("sin resultado no hay nada que anular");
        received.Status.Should().Be(CorrelationStatus.Received);

        var accepted = OrderCorrelation.Open(Receipt(2, Tx1), T0);
        accepted.Accept("ORT-1", T0);
        accepted.Cancel(OrderVersion.Create(1).Value, T0.AddSeconds(1)).Should().BeFalse("la versión anulada ya no es la vigente");
        accepted.Status.Should().Be(CorrelationStatus.Accepted);

        accepted.Cancel(OrderVersion.Create(2).Value, T0.AddSeconds(2)).Should().BeTrue();
        accepted.Cancel(OrderVersion.Create(2).Value, T0.AddSeconds(3)).Should().BeFalse("ya estaba anulada");
        accepted.UpdatedAt.Should().Be(T0.AddSeconds(2));
    }

    [Fact]
    public void Una_orden_anulada_descarta_cualquier_version_posterior_sin_cambiar_nada()
    {
        var correlation = OrderCorrelation.Open(Receipt(1, Tx1), T0);
        correlation.Accept("ORT-1", T0);
        correlation.Cancel(OrderVersion.Create(1).Value, T0.AddSeconds(1));

        var verdict = correlation.Receive(Receipt(2, Tx2), T0.AddSeconds(5));

        verdict.Should().Be(VersionVerdict.Cancelled, "historia funcional XMS-001 §10.2: «Anulada» es final");
        correlation.Status.Should().Be(CorrelationStatus.Cancelled);
        correlation.LastVersion.Value.Should().Be(1);
        correlation.TransactionId.Should().Be(Tx1);
        correlation.UpdatedAt.Should().Be(T0.AddSeconds(1));
    }
}
