using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Infrastructure.Messaging;

namespace Unimar.Xms.Infrastructure.Test.Messaging;

/// <summary>H-02: con adaptadores encendidos y sin Kafka el host no arranca; la bandera solo para desarrollo lo permite y lo advierte.</summary>
public sealed class KafkaRequiredGuardTest
{
    private sealed class ListLogger : ILogger<KafkaRequiredGuard>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private static AdapterSettingsCatalog Catalog(bool allowInert, params string[] enabled) => new(new XmsOptions
    {
        AllowInertConsumer = allowInert,
        Adapters = enabled.ToDictionary(c => c, _ => new AdapterSettings { Enabled = true }, StringComparer.OrdinalIgnoreCase),
    });

    private static Task Start(string? kafka, AdapterSettingsCatalog catalog, ListLogger logger) =>
        new KafkaRequiredGuard(Options.Create(new KafkaOptions { BootstrapServers = kafka ?? string.Empty }), catalog, logger).StartAsync(CancellationToken.None);

    [Fact]
    public async Task Con_adaptadores_encendidos_y_sin_Kafka_el_arranque_falla_y_lista_los_adaptadores()
    {
        var logger = new ListLogger();

        var act = () => Start(null, Catalog(false, "ECO-TST-00", "LGW-ORT-06"), logger);

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("*ECO-TST-00, LGW-ORT-06*Messaging:Kafka:BootstrapServers*Xms:AllowInertConsumer*");
    }

    [Fact]
    public async Task Con_la_bandera_explicita_arranca_inerte_y_lo_advierte_con_los_adaptadores()
    {
        var logger = new ListLogger();

        await Start("", Catalog(true, "ECO-TST-00"), logger);

        var warning = logger.Entries.Should().ContainSingle().Subject;
        warning.Level.Should().Be(LogLevel.Warning);
        warning.Message.Should().Contain("ECO-TST-00").And.Contain("Xms:AllowInertConsumer=true").And.Contain("solo para desarrollo y pruebas");
    }

    [Fact]
    public async Task Con_Kafka_configurado_arranca_sin_ruido_aunque_la_bandera_este_puesta()
    {
        var logger = new ListLogger();

        await Start("localhost:9092", Catalog(true, "ECO-TST-00"), logger);

        logger.Entries.Should().BeEmpty();
    }

    [Fact]
    public async Task Sin_adaptadores_encendidos_no_hace_falta_Kafka()
    {
        var logger = new ListLogger();

        await Start(null, Catalog(false), logger);

        logger.Entries.Should().BeEmpty();
    }

    [Fact]
    public void Un_adaptador_configurado_pero_apagado_no_cuenta()
    {
        var catalog = new AdapterSettingsCatalog(new XmsOptions { Adapters = { ["ECO-TST-00"] = new AdapterSettings { Enabled = false } } });

        var act = () => KafkaRequiredGuard.Verify(new KafkaRequirement(false, false), catalog.Enabled(), new ListLogger());

        act.Should().NotThrow();
    }
}
