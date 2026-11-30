using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Infrastructure.Test.Resilience;

/// <summary>
/// El circuit breaker por adaptador tal como lo cablea <c>AddXmsApplication</c> sobre la shell Resilience (D-045, ADR-0216): clave =
/// código del adaptador, valores de <c>Xms:Adapters:{código}</c> y solo cuenta como fallo la indisponibilidad del tercero y el plazo agotado.
/// </summary>
public sealed class AdapterCircuitBreakerTest
{
    private static readonly AdapterCode Eco = AdapterCode.Parse("ECO-TST-00");
    private static readonly AdapterCode Lgw = AdapterCode.Parse("LGW-ORT-06");

    private static ServiceProvider Provider(TimeSpan? callTimeout = null, double failureRatio = 0.5, int minimumThroughput = 2)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new XmsOptions
        {
            Adapters =
            {
                ["ECO-TST-00"] = new AdapterSettings
                {
                    Enabled = true,
                    CallTimeout = callTimeout ?? TimeSpan.FromSeconds(5),
                    CircuitBreaker = new CircuitBreakerSettings
                    {
                        FailureRatio = failureRatio,
                        MinimumThroughput = minimumThroughput,
                        SamplingDuration = TimeSpan.FromSeconds(30),
                        BreakDuration = TimeSpan.FromSeconds(30),
                    },
                },
            },
        });
        services.AddXmsApplication();
        return services.BuildServiceProvider();
    }

    private static IKeyedCircuitBreaker Breaker(TimeSpan? callTimeout = null, double failureRatio = 0.5, int minimumThroughput = 2) =>
        Provider(callTimeout, failureRatio, minimumThroughput).GetRequiredService<IKeyedCircuitBreaker>();

    private static Task<int> Run(IKeyedCircuitBreaker breaker, AdapterCode adapter, Func<CancellationToken, Task<int>> action) =>
        breaker.ExecuteAsync(AdapterCircuitPolicy.KeyOf(adapter), action, CancellationToken.None).AsTask();

    private static Task<int> Fail(CancellationToken _) => Task.FromException<int>(new ProviderUnavailableException(Eco));

    [Fact]
    public async Task Una_llamada_sana_devuelve_su_resultado()
    {
        var result = await Run(Breaker(), Eco, _ => Task.FromResult(42));

        result.Should().Be(42);
    }

    [Fact]
    public async Task Tras_fallos_de_disponibilidad_el_circuito_se_abre_y_la_llamada_ni_se_intenta()
    {
        var breaker = Breaker();
        for (var i = 0; i < 2; i++)
        {
            await FluentActions.Awaiting(() => Run(breaker, Eco, Fail)).Should().ThrowAsync<ProviderUnavailableException>();
        }

        var called = false;
        var run = () => Run(breaker, Eco, _ =>
        {
            called = true;
            return Task.FromResult(1);
        });

        (await run.Should().ThrowAsync<CircuitOpenException>()).Which.Key.Should().Be("ECO-TST-00");
        called.Should().BeFalse();
    }

    [Fact]
    public async Task Con_una_muestra_de_exitos_y_fallos_alternados_la_proporcion_no_pasa_del_cincuenta_por_ciento_y_con_un_umbral_mayor_no_abre()
    {
        // Contar pasos de la tubería (verificación en caché = éxito, llamada = fallo) deja la proporción en 0,5: con un umbral
        // mayor el circuito no abriría nunca. Por eso el breaker debe recibir solo llamadas HTTP reales.
        var breaker = Breaker(failureRatio: 0.6, minimumThroughput: 4);
        for (var i = 0; i < 20; i++)
        {
            (await Run(breaker, Eco, _ => Task.FromResult(1))).Should().Be(1);
            await FluentActions.Awaiting(() => Run(breaker, Eco, Fail)).Should().ThrowAsync<ProviderUnavailableException>();
        }

        (await Run(breaker, Eco, _ => Task.FromResult(2))).Should().Be(2, "el circuito sigue cerrado");
    }

    [Fact]
    public async Task Con_solo_llamadas_reales_una_caida_sostenida_supera_el_umbral_y_abre_el_circuito()
    {
        var breaker = Breaker(failureRatio: 0.6, minimumThroughput: 4);
        await Run(breaker, Eco, _ => Task.FromResult(1));
        for (var i = 0; i < 4; i++)
        {
            await FluentActions.Awaiting(() => Run(breaker, Eco, Fail)).Should().ThrowAsync<Exception>();
        }

        await FluentActions.Awaiting(() => Run(breaker, Eco, _ => Task.FromResult(1))).Should().ThrowAsync<CircuitOpenException>();
    }

    [Fact]
    public async Task Un_rechazo_de_negocio_u_otro_error_no_abre_el_circuito()
    {
        var breaker = Breaker();
        for (var i = 0; i < 5; i++)
        {
            await FluentActions.Awaiting(() => Run(breaker, Eco, _ => throw new InvalidOperationException("negocio")))
                .Should().ThrowAsync<InvalidOperationException>();
        }

        (await Run(breaker, Eco, _ => Task.FromResult(7))).Should().Be(7);
    }

    [Fact]
    public async Task Cada_adaptador_tiene_su_propio_circuito()
    {
        var breaker = Breaker();
        for (var i = 0; i < 2; i++)
        {
            await FluentActions.Awaiting(() => Run(breaker, Eco, Fail)).Should().ThrowAsync<ProviderUnavailableException>();
        }

        (await Run(breaker, Lgw, _ => Task.FromResult(3))).Should().Be(3);
    }

    [Fact]
    public async Task Superar_el_plazo_de_la_llamada_es_un_fallo_que_el_interruptor_entrega_como_plazo_agotado()
    {
        var breaker = Breaker(TimeSpan.FromMilliseconds(600));

        var run = () => Run(breaker, Eco, async token =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), token);
            return 1;
        });

        (await run.Should().ThrowAsync<CallTimeoutException>()).Which.Key.Should().Be("ECO-TST-00");
    }

    [Fact]
    public async Task Los_plazos_agotados_cuentan_como_fallo_y_abren_el_circuito()
    {
        var breaker = Breaker(TimeSpan.FromMilliseconds(600));
        for (var i = 0; i < 2; i++)
        {
            await FluentActions.Awaiting(() => Run(breaker, Eco, async token =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), token);
                return 1;
            })).Should().ThrowAsync<CallTimeoutException>();
        }

        await FluentActions.Awaiting(() => Run(breaker, Eco, _ => Task.FromResult(1))).Should().ThrowAsync<CircuitOpenException>();
    }

    [Fact]
    public void Solo_la_indisponibilidad_y_el_plazo_agotado_cuentan_como_fallo()
    {
        AdapterCircuitPolicy.CountsAsFailure("ECO-TST-00", new ProviderUnavailableException(Eco)).Should().BeTrue();
        AdapterCircuitPolicy.CountsAsFailure("ECO-TST-00", new Polly.Timeout.TimeoutRejectedException()).Should().BeTrue();
        AdapterCircuitPolicy.CountsAsFailure("ECO-TST-00", new InvalidOperationException("negocio")).Should().BeFalse();
        AdapterCircuitPolicy.CountsAsFailure("ECO-TST-00", new OperationCanceledException()).Should().BeFalse();
    }

    [Fact]
    public void Cada_clave_recibe_los_valores_de_su_adaptador_y_una_clave_ajena_los_de_omision()
    {
        using var provider = Provider(TimeSpan.FromSeconds(7), failureRatio: 0.8, minimumThroughput: 9);
        var monitor = provider.GetRequiredService<IOptionsMonitor<KeyedCircuitBreakerOptions>>();

        var eco = monitor.Get("ECO-TST-00");
        eco.FailureRatio.Should().Be(0.8);
        eco.MinimumThroughput.Should().Be(9);
        eco.CallTimeout.Should().Be(TimeSpan.FromSeconds(7));
        monitor.Get("no-es-un-codigo").Should().BeEquivalentTo(new KeyedCircuitBreakerOptions());
    }

    [Fact]
    public async Task Los_argumentos_nulos_son_errores_de_programacion()
    {
        var breaker = Breaker();

        await FluentActions.Awaiting(async () => await breaker.ExecuteAsync<int>(null!, _ => Task.FromResult(1), CancellationToken.None)).Should().ThrowAsync<ArgumentNullException>();
        await FluentActions.Awaiting(async () => await breaker.ExecuteAsync<int>("ECO-TST-00", (Func<CancellationToken, Task<int>>)null!, CancellationToken.None)).Should().ThrowAsync<ArgumentNullException>();
    }
}
