using Unimar.Xms.Migrator;

// Ctrl+C cancela con elegancia: la migración en curso es transaccional y un rerun la completa.
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

return await MigratorApp.RunAsync(args, new MigratorIo(Environment.GetEnvironmentVariable, Console.Out, Console.Error), cts.Token);
