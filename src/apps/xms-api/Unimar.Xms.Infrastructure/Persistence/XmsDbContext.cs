using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Unimar.Shells.Net.Messaging.Outbox.EfCore.SqlServer;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Infrastructure.Persistence.Entities;

namespace Unimar.Xms.Infrastructure.Persistence;

/// <summary>
/// Contexto de XMS sobre SQL Server (D-003, ADR-0051): la correlación en <c>[xms_correlation]</c>, las equivalencias y los lugares en <c>[xms_homologation]</c>, los mapeos
/// de terceros de cada adaptador en su propio esquema (<c>[xms_lgw_ort06]</c>, D-061) y el inbox y el outbox del bloque de mensajería en <c>[xms_messaging]</c>, en una sola
/// base y una sola transacción.
/// </summary>
public sealed class XmsDbContext(DbContextOptions<XmsDbContext> options) : DbContext(options)
{
    /// <summary>Intercalación de la base: fijada para la base y no por columna.</summary>
    public const string Collation = "Latin1_General_100_CI_AS";

    /// <summary>Plazo de cada comando contra la base; el valor por omisión de SqlClient, declarado.</summary>
    internal const int CommandTimeoutSeconds = 30;

    /// <summary>Correlaciones por adaptador y orden.</summary>
    public DbSet<OrderCorrelation> Correlations => Set<OrderCorrelation>();

    /// <summary>Envíos de SIL recibidos, con su foto (D-058).</summary>
    public DbSet<DispatchRecord> Dispatches => Set<DispatchRecord>();

    /// <summary>Resultados de las anulaciones síncronas por clave de idempotencia (D-058).</summary>
    public DbSet<CancellationRecord> Cancellations => Set<CancellationRecord>();

    /// <summary>Equivalencias SIL → tercero por adaptador (D-011).</summary>
    public DbSet<EquivalenceEntry> Equivalences => Set<EquivalenceEntry>();

    /// <summary>Lugares por código: los sembrados a mano y, por cada código, el último que llegó de MDM (D-011).</summary>
    public DbSet<LocationEntry> Locations => Set<LocationEntry>();

    /// <summary>Proyección de los lugares de MDM por su id: dos empresas con el mismo código tienen cada una su fila (D-011).</summary>
    public DbSet<MdmLocationEntry> MdmLocations => Set<MdmLocationEntry>();

    /// <summary>Mapeo de clientes de SIL al TMS de <c>LGW-ORT-06</c> (D-061), en <c>[xms_lgw_ort06]</c>.</summary>
    public DbSet<Ort06CustomerMappingEntry> Ort06CustomerMappings => Set<Ort06CustomerMappingEntry>();

    /// <summary>Mapeo de transportistas de SIL al TMS de <c>LGW-ORT-06</c> (D-061), en <c>[xms_lgw_ort06]</c>.</summary>
    public DbSet<Ort06CarrierMappingEntry> Ort06CarrierMappings => Set<Ort06CarrierMappingEntry>();

    /// <summary>
    /// Opciones del proveedor: migraciones en este ensamblado e historia en <c>[xms_messaging]</c>. Sin reintento de EF: en el
    /// consumo la unidad de reintento es la entrega completa, que repite el anfitrión con un ámbito nuevo (ADR-0254 D4.2).
    /// </summary>
    public static void ConfigureSqlServer(SqlServerDbContextOptionsBuilder sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        sql.MigrationsAssembly(typeof(XmsDbContext).Assembly.GetName().Name);
        sql.MigrationsHistoryTable("__EFMigrationsHistory", XmsSchemas.Messaging);
        sql.CommandTimeout(CommandTimeoutSeconds);
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.UseCollation(Collation);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(XmsDbContext).Assembly);
        modelBuilder.ApplyMessagingModel(XmsSchemas.Messaging);
    }
}
