using FluentAssertions;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Application.Test.Support;

namespace Unimar.Xms.Application.Test.Resilience;

/// <summary>El cupo deslizante de llamadas: ninguna ventana supera el límite, las primeras salen sin espera y el 429 lo cierra.</summary>
public sealed class CallQuotaTest
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Delay = TimeSpan.FromMinutes(1);
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));

    private static CallQuotaOptions Options(int limit = 60, TimeSpan? window = null, TimeSpan? pause = null) =>
        new() { Limit = limit, Window = window ?? Hour, PauseWithoutRetryAfter = pause ?? TimeSpan.FromMinutes(10) };

    private CallQuota Quota(int limit = 60, int perOrder = 5, TimeSpan? delay = null) =>
        new(Options(limit), new CallProfile(perOrder, delay ?? TimeSpan.Zero), _time);

    [Fact]
    public void Las_primeras_sesenta_salen_seguidas_y_la_siguiente_espera_a_que_venza_la_primera()
    {
        var quota = Quota();
        for (var i = 0; i < 60; i++)
        {
            quota.Take();
        }

        _time.Advance(TimeSpan.FromMinutes(20));

        quota.Used.Should().Be(60);
        quota.Invoking(q => q.Take()).Should().Throw<CallQuotaExhaustedException>().Which.RetryIn.Should().Be(TimeSpan.FromMinutes(40));
        _time.Advance(TimeSpan.FromMinutes(40));
        quota.Invoking(q => q.Take()).Should().NotThrow();
    }

    [Fact]
    public void Ninguna_ventana_de_una_hora_supera_sesenta_ni_con_rafagas_al_filo()
    {
        var quota = Quota();
        var random = new Random(20261228);
        var sent = new List<DateTimeOffset>();
        for (var step = 0; step < 5_000; step++)
        {
            _time.Advance(TimeSpan.FromSeconds(random.Next(0, 30)));
            for (var burst = random.Next(1, 8); burst > 0; burst--)
            {
                try
                {
                    quota.Take();
                    sent.Add(_time.GetUtcNow());
                }
                catch (CallQuotaExhaustedException)
                {
                    break;
                }
            }
        }

        sent.Count.Should().BeGreaterThan(1_000);
        for (var i = 60; i < sent.Count; i++)
        {
            (sent[i] - sent[i - 60]).Should().BeGreaterThanOrEqualTo(Hour, "61 llamadas nunca caben en menos de una hora");
        }
    }

    [Fact]
    public void Una_orden_espera_a_que_quepan_todas_sus_llamadas_y_deja_libres_las_que_no_usa()
    {
        var quota = Quota();
        for (var i = 0; i < 56; i++)
        {
            quota.WaitForOrder().Should().Be(TimeSpan.Zero, $"la orden {i + 1} cabe entera");
            quota.Take();
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        quota.WaitForOrder().Should().Be(Hour - TimeSpan.FromSeconds(56), "quedan 4 y una orden puede necesitar 5: espera a que venza la primera");
        quota.Invoking(q => q.Take()).Should().NotThrow("las 4 libres sirven para una anulación");
    }

    [Fact]
    public void La_ventana_se_alarga_lo_que_puede_tardar_en_salir_una_llamada_ya_contada()
    {
        var quota = Quota(limit: 5, delay: Delay);
        for (var i = 0; i < 5; i++)
        {
            quota.Take();
        }

        quota.WaitForOrder().Should().Be(Hour + Delay);
    }

    [Fact]
    public void Una_llamada_que_no_salio_se_descuenta()
    {
        var quota = Quota(limit: 5);
        var call = quota.Take();

        quota.Return(call);

        quota.Used.Should().Be(0);
        quota.WaitForOrder().Should().Be(TimeSpan.Zero);
    }

    [Theory]
    [InlineData(20, 20)]
    [InlineData(null, 10)]
    [InlineData(300, 60)]
    public void Un_429_cierra_el_cupo_lo_que_pida_el_tercero_diez_minutos_si_no_lo_dice_y_nunca_mas_que_la_ventana(int? retryAfterMinutes, int expectedMinutes)
    {
        var quota = Quota();

        quota.Close(retryAfterMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null);

        quota.WaitForOrder().Should().Be(TimeSpan.FromMinutes(expectedMinutes));
        quota.Invoking(q => q.Take()).Should().Throw<CallQuotaExhaustedException>();
    }

    [Fact]
    public void Un_429_posterior_mas_corto_no_adelanta_la_reapertura()
    {
        var quota = Quota();
        quota.Close(TimeSpan.FromMinutes(30));

        quota.Close(TimeSpan.FromMinutes(1));

        quota.WaitForOrder().Should().Be(TimeSpan.FromMinutes(30));
    }

    [Fact]
    public void Una_configuracion_valida_pasa_y_la_invalida_nombra_su_clave()
    {
        Options().Problems(5).Should().BeEmpty();
        Options(limit: 4).Problems(5).Should().ContainSingle().Which.Should().StartWith("Quota:Limit");
        Options(window: TimeSpan.FromDays(2)).Problems(5).Should().ContainSingle().Which.Should().StartWith("Quota:Window");
        Options(pause: TimeSpan.Zero).Problems(5).Should().ContainSingle().Which.Should().StartWith("Quota:PauseWithoutRetryAfter");
        Options(pause: TimeSpan.FromHours(2)).Problems(5).Should().ContainSingle();
    }

    [Fact]
    public void La_excepcion_de_cupo_se_encuentra_dentro_de_las_que_la_envuelven()
    {
        var quota = new CallQuotaExhaustedException(TimeSpan.FromMinutes(3));

        CallQuotaExhaustedException.In(new InvalidOperationException("fuera", new InvalidOperationException("dentro", quota))).Should().BeSameAs(quota);
        CallQuotaExhaustedException.In(new InvalidOperationException("sin cupo dentro")).Should().BeNull();
        CallQuotaExhaustedException.In(null).Should().BeNull();
    }
}
