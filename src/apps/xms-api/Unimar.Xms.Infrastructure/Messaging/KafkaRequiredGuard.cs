using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Infrastructure.Messaging;

/// <summary>
/// Exige al arrancar que, si hay adaptadores encendidos, exista <c>Messaging:Kafka:BootstrapServers</c> (H-02): sin él el consumidor queda
/// inerte, las filas del outbox se quedan <c>Pending</c> y el host parecería sano. Falla el arranque con la lista de adaptadores.
/// <c>Xms:AllowInertConsumer=true</c> lo permite, solo para desarrollo y pruebas, y lo advierte en el registro. Va ANTES de los demás
/// servicios hospedados de mensajería.
/// </summary>
internal sealed class KafkaRequiredGuard(IOptions<KafkaOptions> kafka, AdapterSettingsCatalog settings, ILogger<KafkaRequiredGuard> logger)
    : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        Verify(new KafkaRequirement(kafka.Value.IsEnabled, settings.AllowInertConsumer), settings.Enabled(), logger);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Lanza <see cref="InvalidOperationException"/> si hay adaptadores encendidos, no hay Kafka y la bandera no lo permite.</summary>
    internal static void Verify(KafkaRequirement requirement, IReadOnlyList<AdapterCode> enabled, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(enabled);
        ArgumentNullException.ThrowIfNull(logger);
        if (enabled.Count == 0 || requirement.KafkaConfigured)
        {
            return;
        }

        var adapters = string.Join(", ", enabled);
        if (!requirement.AllowInert)
        {
            throw new InvalidOperationException(
                $"Adaptadores encendidos ({adapters}) sin Messaging:Kafka:BootstrapServers: no consumirían ninguna orden y el outbox quedaría Pending. "
                + "Configure Kafka; solo en desarrollo o pruebas puede permitirlo con Xms:AllowInertConsumer=true.");
        }

        logger.LogWarning(
            "Xms:AllowInertConsumer=true y sin Messaging:Kafka:BootstrapServers: los adaptadores encendidos ({Adapters}) NO consumen ni publican; "
            + "esto es solo para desarrollo y pruebas, nunca para un entorno real.",
            adapters);
    }
}

/// <summary>Lo que el arranque sabe de Kafka: si está configurado y si se permite arrancar sin él.</summary>
/// <param name="KafkaConfigured">Si <c>Messaging:Kafka:BootstrapServers</c> tiene valor.</param>
/// <param name="AllowInert"><c>Xms:AllowInertConsumer</c>.</param>
internal readonly record struct KafkaRequirement(bool KafkaConfigured, bool AllowInert);
