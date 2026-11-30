using System.Globalization;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Tools.DlqReplay.Replay;

namespace Unimar.Xms.Tools.DlqReplay;

/// <summary>Resultado de analizar los argumentos: lo pedido, la ayuda o un error de uso.</summary>
internal sealed record CommandLineResult(ReplayOptions? Options, string? LogPath, bool ShowHelp, string? Error)
{
    public bool IsValid => Error is null;

    public static CommandLineResult Fail(string error) => new(null, null, false, error);
}

/// <summary>
/// Análisis de argumentos. El código del adaptador es obligatorio y se valida con <see cref="AdapterCode"/>. Por omisión es un
/// SIMULACRO (<c>--dry-run</c>): solo <c>--ejecutar</c> publica, y solo con algún filtro. Ni la conexión ni credenciales se aceptan
/// por argumento (quedarían en el historial y en la lista de procesos): llegan por entorno (S-43).
/// </summary>
internal static class CommandLine
{
    public const string Usage = """
        Uso: reprocesar-dlq.sh --adaptador <CÓDIGO> [filtros] [--ejecutar]

        Repite en su topic de origen (sil.solicitud.evento) las órdenes de la cola de errores dlq.xms-<código>, con la MISMA clave y
        TODAS las cabeceras (ce_*, traceparent, baggage, transactionId), más la marca xms-replay. No borra ni modifica la cola de errores.
        Por omisión SIMULA (--dry-run): lista lo que se repetiría sin publicar nada.

        Obligatorio:
          --adaptador <CÓDIGO>      Un solo adaptador por ejecución (p. ej. LGW-ORT-06).

        Filtros (repetibles los de orden y erpCodigo; con --ejecutar hace falta al menos uno):
          --orden <id>              Id de la orden (la clave del mensaje).
          --erp-codigo <código>     erpCodigo del cuerpo de la orden.
          --desde-offset <n>        Primera posición de la cola de errores (incluida).
          --hasta-offset <n>        Última posición de la cola de errores (incluida).
          --desde <fecha-hora>      Desde esa hora UTC (ISO 8601, p. ej. 2026-11-18T13:00:00Z), por la hora del registro en la cola de errores.
          --hasta <fecha-hora>      Hasta esa hora UTC.

        Control:
          --ejecutar                Publica de verdad. Sin esta opción no se publica nada.
          --dry-run                 Simulacro (es lo que ocurre por omisión).
          --tope <n>                Máximo de mensajes que repite la ejecución (por omisión 10, máximo 1000).
          --registro <ruta>         Archivo JSONL con cada mensaje repetido (por omisión reprocesar-dlq-<ejecución>.jsonl; solo con --ejecutar).
          --ayuda, -h               Esta ayuda.

        Conexión (solo por entorno, nunca por argumento ni archivo):
          Messaging__Kafka__BootstrapServers                              (obligatoria)
          Messaging__Kafka__SecurityProtocol                              (Ssl por omisión; Plaintext exige Messaging__Kafka__AllowPlaintext=true)
          Messaging__Kafka__SslCaLocation / SslCertificateLocation / SslKeyLocation / SslKeyPassword

        Códigos de salida:
          0  correcto (también un simulacro, o ningún mensaje que repetir)
          1  uso incorrecto (argumentos)
          2  sin conexión (variable ausente o inválida, o bróker inaccesible)
          3  fallo al leer o publicar (la ejecución se detuvo; el resumen dice dónde)
        """;

    private static readonly HashSet<string> FlagNames = ["--ejecutar", "--dry-run", "--ayuda", "-h"];

    private static readonly HashSet<string> ValueNames =
        ["--adaptador", "--orden", "--erp-codigo", "--desde-offset", "--hasta-offset", "--desde", "--hasta", "--tope", "--registro"];

    public static CommandLineResult Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var scan = ScanArguments(args);
        if (scan.Error is not null)
        {
            return CommandLineResult.Fail(scan.Error);
        }

        if (scan.Flags.Contains("--ayuda") || scan.Flags.Contains("-h"))
        {
            return new CommandLineResult(null, null, true, null);
        }

        return scan.Flags.Contains("--ejecutar") && scan.Flags.Contains("--dry-run")
            ? CommandLineResult.Fail("--ejecutar y --dry-run se excluyen: elige uno.")
            : Build(scan);
    }

    private static Scan ScanArguments(IReadOnlyList<string> args)
    {
        var scan = new Scan();
        var index = 0;
        while (index < args.Count)
        {
            var arg = args[index];
            if (FlagNames.Contains(arg))
            {
                scan.Flags.Add(arg);
                index++;
            }
            else if (ValueNames.Contains(arg) && index + 1 < args.Count)
            {
                scan.Values.Add((arg, args[index + 1]));
                index += 2;
            }
            else
            {
                scan.Error = ValueNames.Contains(arg) ? $"Falta el valor de {arg}." : $"Argumento desconocido: '{Truncate(arg)}'.";
                return scan;
            }
        }

        return scan;
    }

    private static CommandLineResult Build(Scan scan)
    {
        var code = Single(scan, "--adaptador");
        if (code is null)
        {
            return CommandLineResult.Fail("Falta --adaptador <CÓDIGO>: cada ejecución trabaja con un solo adaptador.");
        }

        var adapter = AdapterCode.Create(code.ToUpperInvariant());
        if (adapter.IsFailure)
        {
            return CommandLineResult.Fail($"El adaptador «{Truncate(code)}» no es un código válido (esperado SIS-FAM-NN, p. ej. LGW-ORT-06): {adapter.Error.Message}");
        }

        var filter = BuildFilter(scan);
        var limit = BuildLimit(scan);
        var error = filter.Error ?? limit.Error;
        if (error is not null)
        {
            return CommandLineResult.Fail(error);
        }

        var execute = scan.Flags.Contains("--ejecutar");
        return execute && !filter.Value!.HasCriteria
            ? CommandLineResult.Fail("Con --ejecutar indica al menos un filtro (--orden, --erp-codigo, --desde-offset, --hasta-offset, --desde o --hasta): la herramienta no decide qué repetir.")
            : new CommandLineResult(new ReplayOptions(adapter.Value, execute, limit.Value, filter.Value!), Single(scan, "--registro"), false, null);
    }

    private static Parsed<ReplayFilter> BuildFilter(Scan scan)
    {
        var from = Offset(scan, "--desde-offset");
        var to = Offset(scan, "--hasta-offset");
        var since = Time(scan, "--desde");
        var until = Time(scan, "--hasta");
        var error = from.Error ?? to.Error ?? since.Error ?? until.Error;
        if (error is null && from.Value > to.Value)
        {
            error = "--desde-offset no puede ser mayor que --hasta-offset.";
        }

        if (error is null && since.Value > until.Value)
        {
            error = "--desde no puede ser posterior a --hasta.";
        }

        return error is not null
            ? new Parsed<ReplayFilter>(null, error)
            : new Parsed<ReplayFilter>(
                new ReplayFilter
                {
                    Orders = Many(scan, "--orden"),
                    ErpCodes = Many(scan, "--erp-codigo"),
                    FromOffset = from.Value,
                    ToOffset = to.Value,
                    From = since.Value,
                    To = until.Value,
                },
                null);
    }

    private static Parsed<int> BuildLimit(Scan scan)
    {
        var raw = Single(scan, "--tope");
        if (raw is null)
        {
            return new Parsed<int>(ReplayOptions.DefaultLimit, null);
        }

        return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var limit) && limit is >= 1 and <= ReplayOptions.MaxLimit
            ? new Parsed<int>(limit, null)
            : new Parsed<int>(0, $"--tope debe ser un entero entre 1 y {ReplayOptions.MaxLimit}.");
    }

    private static Parsed<long?> Offset(Scan scan, string name)
    {
        var raw = Single(scan, name);
        if (raw is null)
        {
            return new Parsed<long?>(null, null);
        }

        return long.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? new Parsed<long?>(value, null)
            : new Parsed<long?>(null, $"{name} debe ser un entero no negativo.");
    }

    private static Parsed<DateTimeOffset?> Time(Scan scan, string name)
    {
        var raw = Single(scan, name);
        if (raw is null)
        {
            return new Parsed<DateTimeOffset?>(null, null);
        }

        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var value)
            ? new Parsed<DateTimeOffset?>(value, null)
            : new Parsed<DateTimeOffset?>(null, $"{name} debe ser una fecha y hora ISO 8601 (p. ej. 2026-11-18T13:00:00Z).");
    }

    private static string? Single(Scan scan, string name) => scan.Values.LastOrDefault(v => v.Name == name).Value;

    private static HashSet<string> Many(Scan scan, string name) =>
        [.. scan.Values.Where(v => v.Name == name).Select(v => v.Value).Where(v => !string.IsNullOrWhiteSpace(v))];

    // Un argumento desconocido podría ser, por error, un secreto: no se repite entero en pantalla.
    private static string Truncate(string value) => value.Length <= 24 ? value : value[..24] + "…";

    private sealed class Scan
    {
        public HashSet<string> Flags { get; } = [];

        public List<(string Name, string Value)> Values { get; } = [];

        public string? Error { get; set; }
    }

    private sealed record Parsed<T>(T? Value, string? Error);
}
