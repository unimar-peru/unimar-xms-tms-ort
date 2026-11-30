using System.Globalization;
using Unimar.Xms.Tools.DlqReplay.Kafka;
using Unimar.Xms.Tools.DlqReplay.Replay;

namespace Unimar.Xms.Tools.DlqReplay;

/// <summary>Códigos de salida (contrato con quien opera y con el script).</summary>
internal static class ExitCodes
{
    public const int Ok = 0;
    public const int Usage = 1;
    public const int Connection = 2;
    public const int Failure = 3;
}

/// <summary>Los puertos con el exterior de la herramienta: lectura y escritura en Kafka.</summary>
internal sealed record ReplayBackend(IDeadLetterSource Source, IReplayPublisher Publisher, IDisposable? Resource);

/// <summary>Entorno y salidas del proceso, inyectados para poder probar la ejecución sin Kafka ni archivos.</summary>
internal sealed record ToolEnvironment(
    Func<string, string?> Variables,
    TextWriter Output,
    TextWriter Error,
    TimeProvider Clock,
    Func<KafkaSettings, ReplayBackend> CreateBackend,
    Func<string, TextWriter> OpenLog)
{
    /// <summary>El entorno real: variables del proceso, consola, Kafka y un archivo de registro.</summary>
    public static ToolEnvironment System() => new(
        Environment.GetEnvironmentVariable,
        Console.Out,
        Console.Error,
        TimeProvider.System,
        settings =>
        {
            var publisher = new KafkaReplayPublisher(settings);
            return new ReplayBackend(new KafkaDeadLetterSource(settings), publisher, publisher);
        },
        path => new StreamWriter(path, append: true));
}

/// <summary>
/// Ejecución de la herramienta, sin tocar el proceso: argumentos, entorno y salidas llegan por parámetro (como el migrador).
/// Orquesta el análisis de argumentos, la conexión y el caso de uso, y traduce el resultado a un resumen y un código de salida.
/// </summary>
internal static class ToolApp
{
    public static async Task<int> RunAsync(IReadOnlyList<string> args, ToolEnvironment env, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(env);
        var parsed = CommandLine.Parse(args);
        if (parsed.ShowHelp)
        {
            await env.Output.WriteLineAsync(CommandLine.Usage).ConfigureAwait(false);
            return ExitCodes.Ok;
        }

        if (!parsed.IsValid)
        {
            await env.Error.WriteLineAsync($"Error de uso: {parsed.Error}").ConfigureAwait(false);
            await env.Error.WriteLineAsync(CommandLine.Usage).ConfigureAwait(false);
            return ExitCodes.Usage;
        }

        var settings = KafkaSettings.FromEnvironment(env.Variables);
        if (settings.IsFailure)
        {
            await env.Error.WriteLineAsync($"Sin conexión: {settings.Error.Message}").ConfigureAwait(false);
            return ExitCodes.Connection;
        }

        return await ExecuteAsync(new Job(parsed.Options!, parsed.LogPath, settings.Value), env, cancellationToken).ConfigureAwait(false);
    }

    private sealed record Job(ReplayOptions Options, string? LogPath, KafkaSettings Settings);

    private static async Task<int> ExecuteAsync(Job job, ToolEnvironment env, CancellationToken cancellationToken)
    {
        var (options, logPath, settings) = (job.Options, job.LogPath, job.Settings);
        var run = new ReplayRun(Guid.NewGuid().ToString("N")[..12], env.Clock);
        var backend = env.CreateBackend(settings);
        using var _ = backend.Resource;
        var path = options.Execute ? logPath ?? $"reprocesar-dlq-{run.Id}.jsonl" : null;
        using var file = path is null ? null : env.OpenLog(path);
        await env.Output.WriteLineAsync(HeaderText(options, run, path)).ConfigureAwait(false);
        try
        {
            var runner = new ReplayRunner(backend.Source, backend.Publisher, new ReplayLog(env.Output, file, env.Clock));
            var summary = await runner.RunAsync(options, run, cancellationToken).ConfigureAwait(false);
            await WriteSummaryAsync(summary, env.Output).ConfigureAwait(false);
            return await ExitAsync(summary, env).ConfigureAwait(false);
        }
        catch (DeadLetterReadException error)
        {
            await env.Error.WriteLineAsync($"Fallo de lectura: {error.Message}").ConfigureAwait(false);
            return error.InnerException is null ? ExitCodes.Failure : ExitCodes.Connection;
        }
        catch (OperationCanceledException)
        {
            await env.Error.WriteLineAsync("Interrumpido: lo ya publicado consta en el registro; es seguro repetir la ejecución.").ConfigureAwait(false);
            return ExitCodes.Failure;
        }
    }

    private static async Task<int> ExitAsync(ReplaySummary summary, ToolEnvironment env)
    {
        if (summary.Succeeded)
        {
            return ExitCodes.Ok;
        }

        await env.Error.WriteLineAsync($"Fallo de publicación: {summary.Failure}").ConfigureAwait(false);
        return ExitCodes.Failure;
    }

    private static string HeaderText(ReplayOptions options, ReplayRun run, string? logPath)
    {
        var mode = options.Execute ? "EJECUCIÓN REAL" : "simulacro (--dry-run): no se publica nada";
        var log = logPath is null ? string.Empty : $", registro {logPath}";
        return string.Create(CultureInfo.InvariantCulture, $"Ejecución {run.Id}: adaptador {options.Adapter}, {mode}, tope {options.Limit}{log}");
    }

    private static Task WriteSummaryAsync(ReplaySummary summary, TextWriter output)
    {
        var skipped = summary.Skipped.Count == 0
            ? string.Empty
            : $" ({string.Join(", ", summary.Skipped.OrderBy(s => s.Key).Select(s => $"{s.Key.Wire()}={s.Value}"))})";
        var action = summary.Executed ? "Republicados" : "Se republicarían (simulacro)";
        var text = string.Create(
            CultureInfo.InvariantCulture,
            $"Resumen: leídos={summary.Read}, {action}={summary.Replayed}, omitidos={summary.SkippedTotal}{skipped}.");
        return output.WriteLineAsync(summary.LimitReached ? text + " Tope alcanzado: puede haber más mensajes que cumplen el filtro sin leer." : text);
    }
}
