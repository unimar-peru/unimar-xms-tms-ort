using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Migrator;

/// <summary>Códigos de salida del migrador (contrato con quien despliega; los mismos que los de MDM y SIL).</summary>
internal static class ExitCodes
{
    public const int Ok = 0;
    public const int Usage = 1;
    public const int Connection = 2;
    public const int Failure = 3;
}

/// <summary>Qué hacer y contra qué base.</summary>
internal sealed record MigrationJob(MigratorCommand Command, string ConnectionString);

/// <summary>Entorno y salidas del proceso, inyectados para poder probar la ejecución.</summary>
internal sealed record MigratorIo(Func<string, string?> Environment, TextWriter Output, TextWriter Error);

/// <summary>
/// Ejecución del migrador de XMS, sin tocar el proceso: argumentos, entorno y salidas llegan por parámetro para poder
/// probarla. Es el paso OFICIAL de despliegue (ADR-0229 §3.6): aplica las migraciones con <see cref="XmsDatabaseMigrator"/>;
/// la API no migra al arrancar.
/// </summary>
internal static class MigratorApp
{
    public static async Task<int> RunAsync(IReadOnlyList<string> args, MigratorIo io, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(io);
        var parsed = CommandLine.Parse(args);
        if (!parsed.IsValid)
        {
            await io.Error.WriteLineAsync($"Error de uso: {parsed.Error}").ConfigureAwait(false);
            await io.Error.WriteLineAsync(CommandLine.Usage).ConfigureAwait(false);
            return ExitCodes.Usage;
        }

        if (parsed.Command == MigratorCommand.Help)
        {
            await io.Output.WriteLineAsync(CommandLine.Usage).ConfigureAwait(false);
            return ExitCodes.Ok;
        }

        var connectionString = ConnectionSettings.Resolve(io.Environment);
        if (connectionString is null)
        {
            await io.Error.WriteLineAsync(
                $"Sin conexión: define {ConnectionSettings.PrimaryVariable} o {ConnectionSettings.FallbackVariable} en el entorno.")
                .ConfigureAwait(false);
            return ExitCodes.Connection;
        }

        if (!ConnectionSettings.TryParse(connectionString, out _))
        {
            await io.Error.WriteLineAsync("Sin conexión: la cadena de conexión del entorno no tiene un formato válido (no se muestra).")
                .ConfigureAwait(false);
            return ExitCodes.Connection;
        }

        return await ExecuteAsync(new MigrationJob(parsed.Command!.Value, connectionString), io, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> ExecuteAsync(MigrationJob job, MigratorIo io, CancellationToken cancellationToken)
    {
        try
        {
            await using var context = new XmsDbContext(new DbContextOptionsBuilder<XmsDbContext>()
                .UseSqlServer(job.ConnectionString, XmsDbContext.ConfigureSqlServer).Options);
            await new Operations(context, io.Output).ExecuteAsync(job.Command, cancellationToken).ConfigureAwait(false);
            return ExitCodes.Ok;
        }
        catch (OperationCanceledException)
        {
            await io.Error.WriteLineAsync("Interrumpido: la operación se canceló. Es seguro repetirla; cada migración es transaccional.")
                .ConfigureAwait(false);
            return ExitCodes.Failure;
        }
        catch (SqlException error) when (error.Number is -1 or 2 or 53 or 18456)
        {
            await io.Error.WriteLineAsync("Sin conexión: no se pudo abrir el servidor SQL (servidor, red o credenciales).").ConfigureAwait(false);
            return ExitCodes.Connection;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Solo tipo y mensaje depurado: ni la cadena ni la contraseña ni la traza (podría arrastrarlas).
            var detail = ConnectionSettings.Redact(error.Message, job.ConnectionString);
            await io.Error.WriteLineAsync($"Fallo de {(job.Command == MigratorCommand.Seed ? "la carga" : "migración")} ({error.GetType().Name}): {FirstLine(detail)}").ConfigureAwait(false);
            return ExitCodes.Failure;
        }
    }

    private static string FirstLine(string text)
    {
        var index = text.IndexOfAny(['\r', '\n']);
        return index < 0 ? text : text[..index];
    }
}

/// <summary>Las operaciones sobre la base, con su contexto y su salida.</summary>
internal sealed class Operations(XmsDbContext db, TextWriter output)
{
    public async Task ExecuteAsync(MigratorCommand command, CancellationToken cancellationToken)
    {
        if (command == MigratorCommand.Status)
        {
            await StatusAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        if (command == MigratorCommand.Seed)
        {
            await OfficialHomologation.SeedAsync(db, output, cancellationToken).ConfigureAwait(false);
            return;
        }

        var applied = await XmsDatabaseMigrator.MigrateAsync(db, cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync(applied == 0
            ? "Migraciones: ninguna pendiente; el esquema ya estaba al día."
            : $"Migraciones: {applied} aplicada(s).").ConfigureAwait(false);
    }

    private async Task StatusAsync(CancellationToken cancellationToken)
    {
        if (!await db.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false))
        {
            var total = db.Database.GetMigrations().Count();
            await output.WriteLineAsync($"Base de datos: no existe todavía. Migraciones pendientes: {total}.").ConfigureAwait(false);
            return;
        }

        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();
        var applied = (await db.Database.GetAppliedMigrationsAsync(cancellationToken).ConfigureAwait(false)).Count();
        await output.WriteLineAsync($"Migraciones: {applied} aplicada(s), {pending.Count} pendiente(s).").ConfigureAwait(false);
        foreach (var name in pending)
        {
            await output.WriteLineAsync($"  pendiente: {name}").ConfigureAwait(false);
        }
    }
}
