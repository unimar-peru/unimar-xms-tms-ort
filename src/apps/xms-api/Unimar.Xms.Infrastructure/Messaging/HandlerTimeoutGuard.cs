using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Adapters;

namespace Unimar.Xms.Infrastructure.Messaging;

/// <summary>
/// Exige al arrancar que <c>Messaging:Kafka:HandlerTimeout</c> supere, en cada adaptador encendido que declare su presupuesto de
/// llamada, la espera del limitador más el plazo HTTP más el margen (D-034): si no, el manejador vencería antes de que el limitador
/// falle como indisponibilidad clasificada. Sin Kafka el consumidor está inerte y no hay plazo del manejador que cuidar. Se ejecuta
/// antes que el consumidor y falla el arranque con los tres valores.
/// </summary>
internal sealed class HandlerTimeoutGuard(IOptions<KafkaOptions> kafka, ProviderCallBudgets budgets) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        Verify(kafka.Value, budgets);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Lanza <see cref="InvalidOperationException"/> con todos los problemas si el plazo del manejador no cubre a algún adaptador encendido.</summary>
    internal static void Verify(KafkaOptions options, ProviderCallBudgets budgets)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(budgets);
        if (!options.IsEnabled)
        {
            return;
        }

        var problems = HandlerTimeoutPolicy.Problems(options.HandlerTimeout, budgets.OfEnabledAdapters());
        if (problems.Count > 0)
        {
            throw new InvalidOperationException($"Configuración incoherente de plazos: {string.Join(" ", problems)}");
        }
    }
}
