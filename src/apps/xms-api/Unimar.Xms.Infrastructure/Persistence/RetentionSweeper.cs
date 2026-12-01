using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Correlation;

namespace Unimar.Xms.Infrastructure.Persistence;

/// <summary>
/// La purga de retención de fondo (G-038): cada <c>Retention:Period</c> borra los envíos y las anulaciones con más de
/// <c>Retention:MaxAge</c> sin actividad. Cada pasada abre su propio ámbito; un fallo (base caída) se registra y la siguiente reintenta:
/// nunca tumba el host.
/// </summary>
internal sealed partial class RetentionSweeper(IServiceProvider services, XmsOptions options, ILogger<RetentionSweeper> logger)
    : BackgroundService
{
    /// <summary>Una configuración incoherente no arranca el host: se dice antes de borrar nada.</summary>
    public override Task StartAsync(CancellationToken cancellationToken) =>
        options.Retention.Problem() is { } problem
            ? throw new InvalidOperationException($"Xms:{problem}")
            : base.StartAsync(cancellationToken);

    private TimeProvider Time => services.GetRequiredService<TimeProvider>();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retention = options.Retention;
        if (!retention.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(retention.Period, Time);
        try
        {
            do
            {
                await SweepOnceAsync(retention, stoppingToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Parada ordenada del host.
        }
    }

    /// <summary>Una pasada: borra lo vencido y lo deja trazado.</summary>
    internal async Task SweepOnceAsync(RetentionSettings retention, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = services.CreateAsyncScope();
            var cutoff = Time.GetUtcNow() - retention.MaxAge;
            var result = await scope.ServiceProvider.GetRequiredService<IRetentionPurge>().PurgeAsync(cutoff, stoppingToken).ConfigureAwait(false);
            Purged(logger, result.Dispatches, result.Cancellations, cutoff);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            Failed(logger, ex);
        }
    }

#pragma warning disable S107 // Una propiedad estructurada por argumento: la plantilla impone la firma.
    [LoggerMessage(Level = LogLevel.Information, Message = "Retención: se purgaron {Dispatches} envíos y {Cancellations} anulaciones anteriores a {Cutoff}.")]
    private static partial void Purged(ILogger logger, int dispatches, int cancellations, DateTimeOffset cutoff);
#pragma warning restore S107

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló la purga de retención; se reintenta en la siguiente pasada.")]
    private static partial void Failed(ILogger logger, Exception error);
}
