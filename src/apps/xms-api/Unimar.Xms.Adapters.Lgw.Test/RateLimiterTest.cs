using System.Diagnostics;
using System.Diagnostics.Metrics;
using FluentAssertions;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Adapters.Lgw.Test;

/// <summary>
/// El limitador de llamadas a LOGAWARE (D-033) que ahora es el de la shell Resilience (D-045), con reloj controlado: la ráfaga no supera
/// el límite, las esperas son ordenadas, el tope de espera falla de forma clasificada, un 429 pausa a todos y las métricas
/// <c>unimar.resilience.ratelimit.*</c> dicen lo ocurrido. El registro de las esperas agotadas y de las pausas lo escribe el transporte
/// (<see cref="RateLimitedTransportTest"/>).
/// </summary>
public sealed class RateLimiterTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset T0 = new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly AdapterCode Call = AdapterCode.Parse("LGW-ORT-06");

    private static CallRateLimiterOptions Options(double perSecond, int burst, TimeSpan? maxWait = null) =>
        new() { PermitsPerSecond = perSecond, Burst = burst, MaxWait = maxWait ?? TimeSpan.FromMinutes(5) };

    private static (Bucket Limiter, ControlledTimeProvider Time) Build(string adapter, CallRateLimiterOptions options)
    {
        var time = new ControlledTimeProvider(T0);
        return (new Bucket(new KeyedCallRateLimiter(new StaticOptionsMonitor<CallRateLimiterOptions>(options), time), adapter), time);
    }

    private static async Task<TimeSpan> TurnAsync(Bucket limiter, ControlledTimeProvider time, CancellationToken token)
    {
        await limiter.WaitForTurnAsync(token);
        return time.Elapsed;
    }

    [Fact]
    public async Task Con_el_cubo_lleno_la_rafaga_sale_sin_esperar_y_la_siguiente_espera_una_ficha()
    {
        var (limiter, time) = Build("TST-RL-01", Options(10, 3));

        for (var i = 0; i < 3; i++)
        {
            var turn = limiter.WaitForTurnAsync(Cancel);
            turn.IsCompletedSuccessfully.Should().BeTrue($"la llamada {i + 1} cabe en la ráfaga");
        }

        var fourth = TurnAsync(limiter, time, Cancel);
        fourth.IsCompleted.Should().BeFalse("la ráfaga se agotó: espera una ficha (100 ms)");
        time.Advance(TimeSpan.FromMilliseconds(99));
        fourth.IsCompleted.Should().BeFalse();
        time.Advance(TimeSpan.FromMilliseconds(1));
        (await fourth.WaitAsync(TimeSpan.FromSeconds(5), Cancel)).Should().Be(TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public async Task Una_rafaga_de_cien_llamadas_nunca_supera_la_rafaga_mas_el_ritmo_en_ninguna_ventana()
    {
        const double perSecond = 10;
        const int burst = 4;
        var (limiter, time) = Build("TST-RL-02", Options(perSecond, burst));
        var turns = Enumerable.Range(0, 100).Select(_ => TurnAsync(limiter, time, Cancel)).ToList();

        for (var i = 0; i < 1200; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(10));
        }

        var admitted = (await Task.WhenAll(turns).WaitAsync(TimeSpan.FromSeconds(5), Cancel)).Order().ToList();
        admitted.Should().HaveCount(100);
        foreach (var window in new[] { 0.1, 0.5, 1.0, 3.0 })
        {
            var most = admitted.Max(from => admitted.Count(at => at >= from && at < from + TimeSpan.FromSeconds(window)));
            most.Should().BeLessThanOrEqualTo((int)Math.Ceiling(burst + (perSecond * window)), $"en una ventana de {window} s");
        }

        (admitted[^1] - admitted[0]).Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(9.5), "cien llamadas a 10 por segundo tardan unos diez");
    }

    [Fact]
    public async Task Las_llamadas_que_esperan_salen_en_el_orden_en_que_llegaron()
    {
        var (limiter, time) = Build("TST-RL-03", Options(5, 1));
        var order = new List<int>();
        var turns = Enumerable.Range(0, 6).Select(async i =>
        {
            await limiter.WaitForTurnAsync(Cancel);
            lock (order)
            {
                order.Add(i);
            }
        }).ToList();

        for (var i = 0; i < 60; i++)
        {
            time.Advance(TimeSpan.FromMilliseconds(50));
        }

        await Task.WhenAll(turns).WaitAsync(TimeSpan.FromSeconds(5), Cancel);
        order.Should().Equal(0, 1, 2, 3, 4, 5);
    }

    [Fact]
    public async Task Pasado_el_tope_de_espera_falla_sin_haber_esperado_y_lo_cuenta()
    {
        var (limiter, time) = Build("TST-RL-04", Options(1, 1, TimeSpan.FromSeconds(2)));
        using var probe = new RateLimitProbe("TST-RL-04");
        await limiter.WaitForTurnAsync(Cancel);
        var second = TurnAsync(limiter, time, Cancel);
        var third = TurnAsync(limiter, time, Cancel);

        var fourth = () => limiter.WaitForTurnAsync(Cancel).AsTask();

        var error = (await fourth.Should().ThrowAsync<RateLimitWaitExceededException>()).Which;
        error.MaxWait.Should().Be(TimeSpan.FromSeconds(2));
        time.Elapsed.Should().Be(TimeSpan.Zero, "falla en el acto: sabe que su turno pasaría del tope");
        time.Advance(TimeSpan.FromSeconds(2));
        (await second.WaitAsync(TimeSpan.FromSeconds(5), Cancel)).Should().Be(TimeSpan.FromSeconds(1));
        (await third.WaitAsync(TimeSpan.FromSeconds(5), Cancel)).Should().Be(TimeSpan.FromSeconds(2), "esperar exactamente el tope es válido");
        probe.Sum(ResilienceMetrics.RateLimitExhaustedName).Should().Be(1);
        probe.Sum(ResilienceMetrics.RateLimitWaitedName).Should().Be(2);
    }

    [Fact]
    public async Task Las_metricas_registran_la_espera_de_cada_llamada_con_la_clave_del_adaptador()
    {
        var (limiter, time) = Build("TST-RL-05", Options(10, 1));
        using var probe = new RateLimitProbe("TST-RL-05");
        await limiter.WaitForTurnAsync(Cancel);
        var waiting = TurnAsync(limiter, time, Cancel);
        time.Advance(TimeSpan.FromMilliseconds(100));
        await waiting.WaitAsync(TimeSpan.FromSeconds(5), Cancel);

        probe.Values(ResilienceMetrics.RateLimitWaitName).Should().Equal(0.0, 0.1);
        probe.Sum(ResilienceMetrics.RateLimitWaitedName).Should().Be(1, "solo la segunda llamada esperó");
        probe.Tags.Should().Contain(new KeyValuePair<string, object?>(ResilienceMetrics.KeyTag, "TST-RL-05"));
    }

    [Fact]
    public async Task Un_429_pausa_a_todos_los_llamadores_y_se_reanuda_sin_rafaga()
    {
        var (limiter, time) = Build("TST-RL-06", Options(10, 3));
        using var probe = new RateLimitProbe("TST-RL-06");

        limiter.Pause(TimeSpan.FromSeconds(10));

        var first = TurnAsync(limiter, time, Cancel);
        var second = TurnAsync(limiter, time, Cancel);
        var third = TurnAsync(limiter, time, Cancel);
        var fourth = TurnAsync(limiter, time, Cancel);
        time.Advance(TimeSpan.FromSeconds(9.9));
        Task.WhenAny(first, second, third, fourth).IsCompleted.Should().BeFalse("nadie sale durante la pausa");
        time.Advance(TimeSpan.FromSeconds(5));
        var admitted = (await Task.WhenAll(first, second, third, fourth).WaitAsync(TimeSpan.FromSeconds(5), Cancel)).Order().ToList();

        admitted[0].Should().Be(TimeSpan.FromSeconds(10), "sale al terminar la pausa");
        admitted.Zip(admitted.Skip(1), (a, b) => b - a).Should().OnlyContain(gap => gap == TimeSpan.FromMilliseconds(100), "reanuda a ritmo sostenido, sin ráfaga");
        probe.Sum(ResilienceMetrics.RateLimitPausedName).Should().Be(1);
    }

    [Fact]
    public async Task Una_pausa_que_llega_con_la_llamada_ya_dormida_la_hace_esperar_de_nuevo()
    {
        var (limiter, time) = Build("TST-RL-07", Options(1, 1));
        await limiter.WaitForTurnAsync(Cancel);
        var sleeping = TurnAsync(limiter, time, Cancel);

        limiter.Pause(TimeSpan.FromSeconds(5));
        time.Advance(TimeSpan.FromSeconds(1));

        sleeping.IsCompleted.Should().BeFalse("su ficha vencía a 1 s, pero la pausa dura 5 s");
        time.Advance(TimeSpan.FromSeconds(4));
        (await sleeping.WaitAsync(TimeSpan.FromSeconds(5), Cancel)).Should().Be(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Una_pausa_mayor_que_el_tope_de_espera_hace_fallar_a_las_que_ya_esperaban_pasado_el_tope()
    {
        var (limiter, time) = Build("TST-RL-08", Options(1, 1, TimeSpan.FromSeconds(3)));
        await limiter.WaitForTurnAsync(Cancel);
        var sleeping = TurnAsync(limiter, time, Cancel);

        limiter.Pause(TimeSpan.FromSeconds(60));
        time.Advance(TimeSpan.FromSeconds(1));

        await sleeping.Awaiting(t => t.WaitAsync(TimeSpan.FromSeconds(5), Cancel)).Should().ThrowAsync<RateLimitWaitExceededException>();
        var late = () => limiter.WaitForTurnAsync(Cancel).AsTask();
        await late.Should().ThrowAsync<RateLimitWaitExceededException>("la pausa vigente pasa del tope");
    }

    [Fact]
    public async Task Sin_Retry_After_la_pausa_es_la_configurada_y_nunca_pasa_del_maximo()
    {
        var options = new CallRateLimiterOptions { PermitsPerSecond = 1000, Burst = 1, MaxWait = TimeSpan.FromMinutes(10), DefaultPause = TimeSpan.FromSeconds(7), MaxPause = TimeSpan.FromSeconds(20) };
        var (limiter, time) = Build("TST-RL-09", options);

        limiter.Pause(null);
        var byDefault = TurnAsync(limiter, time, Cancel);
        time.Advance(TimeSpan.FromSeconds(7));
        (await byDefault.WaitAsync(TimeSpan.FromSeconds(5), Cancel)).Should().Be(TimeSpan.FromSeconds(7));

        limiter.Pause(TimeSpan.FromHours(3));
        var capped = TurnAsync(limiter, time, Cancel);
        time.Advance(TimeSpan.FromSeconds(20));
        (await capped.WaitAsync(TimeSpan.FromSeconds(5), Cancel)).Should().Be(TimeSpan.FromSeconds(27), "la cabecera desmedida se recorta al máximo");
    }

    [Fact]
    public async Task Una_pausa_de_cero_segundos_no_frena_ni_se_cuenta()
    {
        var (limiter, _) = Build("TST-RL-10", Options(10, 2));
        using var probe = new RateLimitProbe("TST-RL-10");

        limiter.Pause(TimeSpan.Zero);

        limiter.WaitForTurnAsync(Cancel).IsCompletedSuccessfully.Should().BeTrue();
        probe.Sum(ResilienceMetrics.RateLimitPausedName).Should().Be(0);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Una_llamada_cancelada_devuelve_su_ficha_si_nadie_reservo_detras()
    {
        var (limiter, time) = Build("TST-RL-11", Options(1, 1));
        await limiter.WaitForTurnAsync(Cancel);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var cancelled = TurnAsync(limiter, time, cts.Token);

        await cts.CancelAsync();

        await cancelled.Awaiting(t => t.WaitAsync(TimeSpan.FromSeconds(5), Cancel)).Should().ThrowAsync<OperationCanceledException>();
        var next = TurnAsync(limiter, time, Cancel);
        time.Advance(TimeSpan.FromSeconds(1));
        (await next.WaitAsync(TimeSpan.FromSeconds(5), Cancel)).Should().Be(TimeSpan.FromSeconds(1), "heredó la ficha de la llamada cancelada, no esperó dos");
    }

    [Fact]
    public void Un_limitador_no_se_arma_con_opciones_invalidas()
    {
        var act = () => new CallRateLimiter(Call.Value, new CallRateLimiterOptions { PermitsPerSecond = 0 }, TimeProvider.System);

        act.Should().Throw<ArgumentException>().WithMessage("*PermitsPerSecond*");
    }

    [Fact]
    public void Los_valores_por_omision_son_validos_y_conservadores()
    {
        var defaults = new CallRateLimiterOptions();

        defaults.Problems().Should().BeEmpty();
        defaults.PermitsPerSecond.Should().Be(5);
        defaults.Burst.Should().Be(5);
        defaults.MaxWait.Should().Be(TimeSpan.FromSeconds(30));
        defaults.DefaultPause.Should().Be(TimeSpan.FromSeconds(30));
        defaults.MaxPause.Should().Be(TimeSpan.FromMinutes(5));
    }

    public static TheoryData<CallRateLimiterOptions, string> InvalidOptions => new()
    {
        { new CallRateLimiterOptions { PermitsPerSecond = 0 }, "PermitsPerSecond" },
        { new CallRateLimiterOptions { PermitsPerSecond = -1 }, "PermitsPerSecond" },
        { new CallRateLimiterOptions { PermitsPerSecond = 1001 }, "PermitsPerSecond" },
        { new CallRateLimiterOptions { PermitsPerSecond = double.NaN }, "PermitsPerSecond" },
        { new CallRateLimiterOptions { Burst = 0 }, "Burst" },
        { new CallRateLimiterOptions { Burst = 10_001 }, "Burst" },
        { new CallRateLimiterOptions { MaxWait = TimeSpan.Zero }, "MaxWait" },
        { new CallRateLimiterOptions { MaxWait = TimeSpan.FromSeconds(-3) }, "MaxWait" },
        { new CallRateLimiterOptions { DefaultPause = TimeSpan.Zero }, "DefaultPause" },
        { new CallRateLimiterOptions { MaxPause = TimeSpan.Zero }, "DefaultPause" },
        { new CallRateLimiterOptions { DefaultPause = TimeSpan.FromMinutes(10), MaxPause = TimeSpan.FromMinutes(5) }, "DefaultPause" },
    };

    [Theory]
    [MemberData(nameof(InvalidOptions))]
    public void La_configuracion_invalida_se_dice_con_la_clave_afectada(CallRateLimiterOptions options, string key)
    {
        options.Problems().Should().ContainSingle().Which.Should().Contain($"RateLimit:{key}");
    }

    [Fact]
    public void La_configuracion_de_LOGAWARE_incluye_el_limite_y_lo_valida_al_armar_la_conexion()
    {
        var options = Kit.Options("http://localhost", o => o.RateLimit.Burst = 0);

        options.Problems().Should().ContainSingle().Which.Should().Contain("RateLimit:Burst");
        var act = () => Kit.Connect(Kit.Runtime(options));
        act.Should().Throw<InvalidOperationException>().WithMessage("*RateLimit:Burst*");
    }

    /// <summary>La cubeta de UN adaptador sobre el limitador por clave de la shell: fija la clave para que las llamadas de prueba queden como estaban.</summary>
    private sealed record Bucket(KeyedCallRateLimiter Inner, string Key)
    {
        public ValueTask WaitForTurnAsync(CancellationToken cancellationToken) => Inner.WaitForTurnAsync(Key, cancellationToken);

        public void Pause(TimeSpan? retryAfter) => Inner.Pause(Key, retryAfter);
    }

    /// <summary>Escucha las métricas del limitador de UN adaptador (otras pruebas corren en paralelo con otros códigos).</summary>
    private sealed class RateLimitProbe : IDisposable
    {
        private readonly string _adapter;
        private readonly MeterListener _listener = new();
        private readonly List<(string Name, double Value)> _values = [];
        private readonly List<KeyValuePair<string, object?>> _tags = [];

#pragma warning disable S107 // La forma de MeasurementCallback<T> la impone la BCL: 4 parámetros.
        public RateLimitProbe(string adapter)
        {
            _adapter = adapter;
            _listener.InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Name == ResilienceMetrics.MeterName && instrument.Name.StartsWith("unimar.resilience.ratelimit.", StringComparison.Ordinal))
                {
                    l.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<long>((i, v, t, _) => Add(i, v, t));
            _listener.SetMeasurementEventCallback<double>((i, v, t, _) => Add(i, v, t));
            _listener.Start();
        }
#pragma warning restore S107

        public IReadOnlyList<KeyValuePair<string, object?>> Tags
        {
            get
            {
                lock (_values)
                {
                    return [.. _tags];
                }
            }
        }

        public double Sum(string name)
        {
            lock (_values)
            {
                return _values.Where(v => v.Name == name).Sum(v => v.Value);
            }
        }

        public IReadOnlyList<double> Values(string name)
        {
            lock (_values)
            {
                return [.. _values.Where(v => v.Name == name).Select(v => Math.Round(v.Value, 3))];
            }
        }

        public void Dispose() => _listener.Dispose();

        private void Add(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            if (!tags.ToArray().Any(t => t.Key == ResilienceMetrics.KeyTag && Equals(t.Value, _adapter)))
            {
                return;
            }

            lock (_values)
            {
                _values.Add((instrument.Name, value));
                _tags.AddRange(tags.ToArray());
            }
        }
    }
}
