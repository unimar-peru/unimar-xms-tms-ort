using Microsoft.EntityFrameworkCore;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Migrator;

/// <summary>
/// La homologación oficial de LGW-ORT-06 para QA, UAT y PRODUCCIÓN (subcomando <c>seed</c>): ejecuta <c>Seed/lgw-ort06-homologacion-oficial.sql</c>, que
/// viaja dentro del ejecutable, e informa de los terminales portuarios que siguen sin datos.
/// </summary>
internal static class OfficialHomologation
{
    private const string Script = "Unimar.Xms.Migrator.Seed.lgw-ort06-homologacion-oficial.sql";

    /// <summary>Los terminales de las rutas de esta fase, con su código de MDM.</summary>
    public static readonly IReadOnlyList<string> Terminals = ["PEPAI-TERMINALES-POR", "PECLL-DP-WORLD-CALLA", "PECLL-APM-TERMINALS", "PECHY-COSCO-SHIPPING"];

    /// <summary>El SQL oficial.</summary>
    public static async Task<string> ReadAsync(CancellationToken cancellationToken)
    {
        await using var stream = typeof(OfficialHomologation).Assembly.GetManifestResourceStream(Script)
            ?? throw new InvalidOperationException($"Falta el recurso {Script} en el ejecutable.");
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Carga la homologación y escribe cuántas filas cambió y qué terminales faltan.</summary>
    public static async Task SeedAsync(XmsDbContext db, TextWriter output, CancellationToken cancellationToken)
    {
        if (!await db.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("no se pudo abrir la base: no existe todavía (ejecuta «migrate» antes de «seed») o el servidor no responde.");
        }

        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Count();
        if (pending > 0)
        {
            throw new InvalidOperationException($"hay {pending} migración(es) pendiente(s): ejecuta «migrate» antes de «seed».");
        }

        var changed = await db.Database.ExecuteSqlRawAsync(await ReadAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        await output.WriteLineAsync(changed == 0
            ? "Homologación oficial de LGW-ORT-06: ya estaba al día."
            : $"Homologación oficial de LGW-ORT-06: {changed} fila(s) creada(s) o corregida(s).").ConfigureAwait(false);
        var loaded = await db.Locations.AsNoTracking().Where(l => l.Active && Terminals.Contains(l.PlaceCode)).Select(l => l.PlaceCode)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var missing = Terminals.Except(loaded, StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
        {
            await output.WriteLineAsync($"Aviso: sin dirección cargada para {string.Join(", ", missing)}. XMS rechaza las órdenes que embarcan por ahí.").ConfigureAwait(false);
        }
    }
}
