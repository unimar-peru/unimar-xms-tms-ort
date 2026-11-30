using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Infrastructure.Persistence.Configurations;

/// <summary>
/// Mapa de la tabla de correlación <c>[xms_correlation].[OrderCorrelations]</c> (RF-XMS-014). Una fila por (adaptador, orden);
/// la familia y el sistema del adaptador son columnas calculadas persistidas para filtrar el rastro por prefijo.
/// </summary>
internal sealed class OrderCorrelationConfiguration : IEntityTypeConfiguration<OrderCorrelation>
{
    private const string BinaryCollation = "Latin1_General_100_BIN2";
    private const string FamilySql = "LEFT([AdapterCode], LEN([AdapterCode]) - 3)";
    private const string SystemSql = "LEFT([AdapterCode], CHARINDEX('-', [AdapterCode]) - 1)";

    public void Configure(EntityTypeBuilder<OrderCorrelation> builder)
    {
        builder.ToTable("OrderCorrelations", XmsSchemas.Correlation);
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();

        builder.Property(c => c.Adapter).HasColumnName("AdapterCode").HasMaxLength(16).IsUnicode(false)
            .HasConversion(new ValueConverter<AdapterCode, string>(v => v.ToString(), v => AdapterCode.Parse(v))).IsRequired();
        builder.Property<string>("AdapterFamily").HasMaxLength(16).IsUnicode(false).HasComputedColumnSql(FamilySql, stored: true);
        builder.Property<string>("AdapterSystem").HasMaxLength(8).IsUnicode(false).HasComputedColumnSql(SystemSql, stored: true);

        builder.Property(c => c.OrderId).HasMaxLength(OrderId.MaxLength).UseCollation(BinaryCollation)
            .HasConversion(new ValueConverter<OrderId, string>(v => v.Value, v => OrderId.Create(v).Value)).IsRequired();
        builder.Property(c => c.TransactionId).HasMaxLength(16).IsUnicode(false)
            .HasConversion(new ValueConverter<TransactionId, string>(v => v.Value, v => TransactionId.Create(v).Value)).IsRequired();
        builder.Property(c => c.ErpCodigo).HasMaxLength(ErpCodigo.MaxLength).UseCollation(BinaryCollation)
            .HasConversion(new ValueConverter<ErpCodigo?, string?>(v => v == null ? null : v.Value, v => v == null ? null : ErpCodigo.Create(v).Value));
        builder.Property(c => c.OrtNumber).HasMaxLength(64);
        builder.Property(c => c.LastVersion)
            .HasConversion(new ValueConverter<OrderVersion, long>(v => v.Value, v => OrderVersion.Create(v).Value)).IsRequired();
        builder.Property(c => c.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(c => c.RejectionCode).HasMaxLength(128);
        builder.Property(c => c.CreatedAt).IsRequired();
        builder.Property(c => c.UpdatedAt).IsRequired();
        builder.Property<byte[]>("RowVersion").IsRowVersion();

        builder.HasIndex(c => new { c.Adapter, c.OrderId }).IsUnique().HasDatabaseName("UX_OrderCorrelations_Adapter_Order");
        builder.HasIndex(c => c.TransactionId).HasDatabaseName("IX_OrderCorrelations_Transaction");
        builder.HasIndex(c => new { c.Adapter, c.ErpCodigo }).HasDatabaseName("IX_OrderCorrelations_Adapter_Erp")
            .HasFilter("[ErpCodigo] IS NOT NULL");
        // D-028: el vigilante de órdenes huérfanas busca solo las «en curso» (pocas) por antigüedad, sin recorrer la tabla.
        builder.HasIndex(c => new { c.Adapter, c.UpdatedAt }).HasDatabaseName("IX_OrderCorrelations_InFlight")
            .HasFilter("[Status] = 'Received'");
        builder.HasIndex("AdapterFamily").HasDatabaseName("IX_OrderCorrelations_Family");
    }
}
