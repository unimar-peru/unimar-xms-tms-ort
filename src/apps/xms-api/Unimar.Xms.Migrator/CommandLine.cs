namespace Unimar.Xms.Migrator;

/// <summary>Subcomandos del migrador (los mismos nombres que los de MDM y SIL, para que el despliegue los llame igual).</summary>
internal enum MigratorCommand
{
    Migrate,
    Seed,
    Status,
    Help,
}

/// <summary>Resultado de analizar los argumentos: un comando o un error de uso.</summary>
internal sealed record CommandLineResult(MigratorCommand? Command, string? Error)
{
    public bool IsValid => Command is not null;
}

/// <summary>
/// Análisis de argumentos. Admite un único subcomando; sin ninguno, <c>migrate</c>. La cadena de conexión NO se acepta por
/// argumento (quedaría en el historial del intérprete y en la lista de procesos): llega solo por entorno (S-43).
/// </summary>
internal static class CommandLine
{
    public const string Usage = """
        Uso: Unimar.Xms.Migrator [subcomando]

        Subcomandos:
          migrate     Aplica las migraciones pendientes (crea la base si no existe). Por defecto.
          seed        Carga la homologación oficial de LGW-ORT-06 (unidad, tipo de servicio y centro de costo) para QA, UAT y
                      PRODUCCIÓN, y avisa de los terminales portuarios sin dirección. Después de migrate.
          status      Informa de las migraciones aplicadas y pendientes. No modifica nada.
          --help, -h  Muestra esta ayuda.

        Las semillas de scripts/dev-infra/semillas son ficticias: no se cargan en esos entornos.

        Conexión (solo por entorno, nunca por argumento ni archivo), en este orden:
          ConnectionStrings__Xms
          XMS_MIGRATIONS_CONNECTION

        Los subcomandos son idempotentes: repetirlos no cambia nada.

        Códigos de salida:
          0  correcto
          1  uso incorrecto (argumentos)
          2  sin conexión (variable ausente, cadena inválida o servidor inaccesible)
          3  fallo de migración (o interrupción con Ctrl+C)
        """;

    private static readonly Dictionary<string, MigratorCommand> Subcommands = new()
    {
        ["migrate"] = MigratorCommand.Migrate,
        ["seed"] = MigratorCommand.Seed,
        ["status"] = MigratorCommand.Status,
        ["--help"] = MigratorCommand.Help,
        ["-h"] = MigratorCommand.Help,
        ["help"] = MigratorCommand.Help,
    };

    public static CommandLineResult Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Count == 0)
        {
            return new CommandLineResult(MigratorCommand.Migrate, null);
        }

        if (args.Count > 1)
        {
            return new CommandLineResult(null, "Se esperaba un único subcomando.");
        }

        var arg = args[0];
        if (Subcommands.TryGetValue(arg.ToLowerInvariant(), out var command))
        {
            return new CommandLineResult(command, null);
        }

        return IsConnectionOption(arg)
            ? new CommandLineResult(null, "La cadena de conexión no se acepta por argumento: usa ConnectionStrings__Xms o XMS_MIGRATIONS_CONNECTION.")
            : new CommandLineResult(null, $"Subcomando desconocido: '{Truncate(arg)}'.");
    }

    private static bool IsConnectionOption(string arg) =>
        arg.Contains("connection", StringComparison.OrdinalIgnoreCase)
        || arg.Contains("password", StringComparison.OrdinalIgnoreCase)
        || arg.Contains("Server=", StringComparison.OrdinalIgnoreCase)
        || arg.Contains("Data Source", StringComparison.OrdinalIgnoreCase);

    // Un argumento desconocido podría ser, por error, la propia cadena: no se repite entero en pantalla.
    private static string Truncate(string value) => value.Length <= 24 ? value : value[..24] + "…";
}
