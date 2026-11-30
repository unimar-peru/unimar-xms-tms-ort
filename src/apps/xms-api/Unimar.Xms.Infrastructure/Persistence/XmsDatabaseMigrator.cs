using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Unimar.Xms.Infrastructure.Persistence;

/// <summary>
/// Solo para <c>dotnet ef</c>: <c>migrations add</c> genera el modelo sin conectarse, con una cadena ficticia que nunca se abre;
/// para <c>database update</c> contra una base real, la cadena va en <c>XMS_MIGRATIONS_CONNECTION</c>, nunca en un archivo. Quien
/// despliega usa <c>Unimar.Xms.Migrator</c>.
/// </summary>
internal sealed class XmsDesignTimeDbContextFactory : IDesignTimeDbContextFactory<XmsDbContext>
{
    public XmsDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<XmsDbContext>()
            .UseSqlServer(
                Environment.GetEnvironmentVariable("XMS_MIGRATIONS_CONNECTION")
                    ?? "Server=design-time;Database=unimar_xms;Integrated Security=true;TrustServerCertificate=true",
                XmsDbContext.ConfigureSqlServer)
            .Options);
}

/// <summary>
/// Aplica las migraciones pendientes de XMS, como lo hace quien despliega (el comando <c>Unimar.Xms.Migrator</c>). La API no
/// migra al arrancar. La base puede no existir: la primera migración la crea con la intercalación del modelo.
/// </summary>
public static class XmsDatabaseMigrator
{
    /// <summary>Aplica las migraciones pendientes y devuelve cuántas fueron (0 si el esquema ya estaba al día).</summary>
    public static async Task<int> MigrateAsync(XmsDbContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var pending = (await context.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).Count();
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        return pending;
    }
}
