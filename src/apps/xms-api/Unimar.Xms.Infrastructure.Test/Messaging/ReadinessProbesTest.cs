using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Infrastructure.Messaging;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure.Test.Messaging;

/// <summary>B-09: las sondas de disponibilidad de la base y de Kafka (metadata con caché de 10 a 15 s).</summary>
public sealed class ReadinessProbesTest
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private sealed class SteppedTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan span) => _now += span;
    }

    private static IOptions<KafkaOptions> Kafka(string? servers) => Options.Create(new KafkaOptions { BootstrapServers = servers ?? string.Empty });

    [Fact]
    public async Task Sin_Kafka_configurado_la_sonda_esta_lista_sin_pedir_metadata()
    {
        var calls = 0;
        var probe = new KafkaReadinessProbe(Kafka(null), TimeProvider.System, (_, _) =>
        {
            calls++;
            return false;
        });

        (await probe.IsReadyAsync(Cancel)).Should().BeTrue();
        calls.Should().Be(0);
    }

    [Fact]
    public async Task La_metadata_se_pide_una_vez_por_ventana_de_12_segundos_y_luego_de_nuevo()
    {
        var calls = 0;
        var time = new SteppedTime();
        var probe = new KafkaReadinessProbe(Kafka("localhost:9092"), time, (_, _) =>
        {
            calls++;
            return true;
        });

        (await probe.IsReadyAsync(Cancel)).Should().BeTrue();
        time.Advance(TimeSpan.FromSeconds(11));
        (await probe.IsReadyAsync(Cancel)).Should().BeTrue();
        calls.Should().Be(1, "dentro de la caché no se vuelve a preguntar al bróker");

        time.Advance(TimeSpan.FromSeconds(2));
        (await probe.IsReadyAsync(Cancel)).Should().BeTrue();
        calls.Should().Be(2);
        KafkaReadinessProbe.CacheDuration.Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(10)).And.BeLessThanOrEqualTo(TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task Una_caida_se_recuerda_igual_y_se_recupera_al_vencer_la_caché()
    {
        var answers = new Queue<bool>([false, true]);
        var time = new SteppedTime();
        var probe = new KafkaReadinessProbe(Kafka("localhost:9092"), time, (_, _) => answers.Dequeue());

        (await probe.IsReadyAsync(Cancel)).Should().BeFalse();
        (await probe.IsReadyAsync(Cancel)).Should().BeFalse("sigue dentro de la ventana");
        time.Advance(KafkaReadinessProbe.CacheDuration);
        (await probe.IsReadyAsync(Cancel)).Should().BeTrue();
    }

    [Fact]
    public async Task Con_un_bootstrap_inalcanzable_la_metadata_real_falla_dentro_del_plazo_sin_lanzar()
    {
        var probe = new KafkaReadinessProbe(Kafka("localhost:1"), TimeProvider.System);
        var started = System.Diagnostics.Stopwatch.StartNew();

        (await probe.IsReadyAsync(Cancel)).Should().BeFalse();

        started.Elapsed.Should().BeLessThan(KafkaReadinessProbe.MetadataTimeout + TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Con_una_base_inalcanzable_la_sonda_de_SQL_falla_dentro_del_plazo_sin_lanzar()
    {
        var services = new ServiceCollection();
        services.AddDbContext<XmsDbContext>(options => options.UseSqlServer("Server=127.0.0.1,1;Database=x;User Id=sa;Password=x;TrustServerCertificate=true;Connect Timeout=2", XmsDbContext.ConfigureSqlServer));
        await using var provider = services.BuildServiceProvider();
        var probe = new SqlReadinessProbe(provider.GetRequiredService<IServiceScopeFactory>());
        var started = System.Diagnostics.Stopwatch.StartNew();

        (await probe.IsReadyAsync(Cancel)).Should().BeFalse();

        started.Elapsed.Should().BeLessThan(SqlReadinessProbe.Timeout + TimeSpan.FromSeconds(5));
        probe.Name.Should().Be("sql");
    }
}
