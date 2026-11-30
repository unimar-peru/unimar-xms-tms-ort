using Unimar.Xms.Tools.DlqReplay;

// Ctrl+C detiene la ejecución entre mensajes: lo ya publicado consta en el registro y repetir es seguro.
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

return await ToolApp.RunAsync(args, ToolEnvironment.System(), cts.Token);
