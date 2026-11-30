using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Infrastructure.Messaging;

/// <summary>
/// Vigilante de órdenes «en curso» sin resultado (D-028): un servicio de fondo con un ciclo por adaptador encendido, cada uno con
/// su periodo, su antigüedad máxima y su tope por pasada (<c>OrphanWatch</c>). Cada pasada abre su propio ámbito, consulta y lo
/// cierra: no retiene conexión entre pasadas ni compite con el consumo, que corre en sus propios hilos. Solo detecta y avisa; no
/// reprocesa. Un fallo de la pasada (base caída) se registra y el ciclo sigue: el vigilante nunca tumba el host.
/// </summary>
internal sealed class StaleOrderWatchdog(IServiceScopeFactory scopes, AdapterSettingsCatalog settings, ILogger<StaleOrderWatchdog> logger)
    : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var loops = settings.Enabled()
            .Where(code => settings.For(code).OrphanWatch.Enabled)
            .Select(code => Task.Run(() => WatchAsync(code, settings.For(code).OrphanWatch, stoppingToken), stoppingToken));
        return Task.WhenAll(loops);
    }

    private async Task WatchAsync(AdapterCode adapter, OrphanWatchSettings watch, CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(watch.Period);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await SweepOnceAsync(adapter, watch, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Parada ordenada del host.
        }
    }

    private async Task SweepOnceAsync(AdapterCode adapter, OrphanWatchSettings watch, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var query = new StaleOrderQuery(adapter, watch.MaxAge, watch.MaxPerSweep);
            await scope.ServiceProvider.GetRequiredService<StaleOrderSweeper>().SweepAsync(query, stoppingToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Falló la pasada del vigilante de órdenes en curso de {Adapter}; se reintenta en la siguiente.", adapter);
        }
    }
}
