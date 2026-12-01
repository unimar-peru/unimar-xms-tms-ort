using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Infrastructure.Persistence.Configurations;

/// <summary>Mapa de <c>[xms_correlation].[Dispatches]</c>: un envío de SIL por fila, clave = <c>ce_id</c> (D-058).</summary>
internal sealed class DispatchRecordConfiguration : IEntityTypeConfiguration<DispatchRecord>
{
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    public void Configure(EntityTypeBuilder<DispatchRecord> builder)
    {
        builder.ToTable("Dispatches", XmsSchemas.Correlation);
        builder.HasKey(d => d.DispatchId);
        builder.Property(d => d.DispatchId).ValueGeneratedNever();
        builder.Property(d => d.Adapter).HasColumnName("AdapterCode").HasMaxLength(16).IsUnicode(false)
            .HasConversion(new ValueConverter<AdapterCode, string>(v => v.ToString(), v => AdapterCode.Parse(v))).IsRequired();
        builder.Property(d => d.OrderId).HasMaxLength(OrderId.MaxLength).UseCollation(BinaryCollation)
            .HasConversion(new ValueConverter<OrderId, string>(v => v.Value, v => OrderId.Create(v).Value)).IsRequired();
        builder.Property(d => d.Version)
            .HasConversion(new ValueConverter<OrderVersion, long>(v => v.Value, v => OrderVersion.Create(v).Value)).IsRequired();
        builder.Property(d => d.ErpCodigo).HasMaxLength(ErpCodigo.MaxLength).UseCollation(BinaryCollation)
            .HasConversion(new ValueConverter<ErpCodigo?, string?>(v => v == null ? null : v.Value, v => v == null ? null : ErpCodigo.Create(v).Value));
        builder.Property(d => d.TargetSystemCode).HasMaxLength(40).IsUnicode(false).IsRequired();
        builder.Property(d => d.TargetSystemMdmReferenceId).IsRequired();
        builder.Property(d => d.Photo).IsRequired();
        builder.Property(d => d.ReceivedAt).IsRequired();
        builder.HasIndex(d => new { d.Adapter, d.OrderId }).HasDatabaseName("IX_Dispatches_Adapter_Order");
    }
}

/// <summary>Mapa de <c>[xms_correlation].[Cancellations]</c>: el resultado de una anulación por su clave de idempotencia (D-058).</summary>
internal sealed class CancellationRecordConfiguration : IEntityTypeConfiguration<CancellationRecord>
{
    public void Configure(EntityTypeBuilder<CancellationRecord> builder)
    {
        builder.ToTable("Cancellations", XmsSchemas.Correlation);
        builder.HasKey(c => c.IdempotencyKey);
        builder.Property(c => c.IdempotencyKey).HasMaxLength(CancellationRecord.KeyMaxLength).IsUnicode(false);
        builder.Property(c => c.DispatchId).IsRequired();
        builder.Property(c => c.Caller).HasMaxLength(CancellationRecord.CallerMaxLength).IsUnicode(false).IsRequired();
        builder.Property(c => c.Accepted).IsRequired();
        builder.Property(c => c.ExternalReference).HasMaxLength(64);
        builder.Property(c => c.ReasonCode).HasMaxLength(128);
        builder.Property(c => c.Reason).HasMaxLength(500);
        builder.Property(c => c.CreatedAt).IsRequired();
        builder.HasIndex(c => c.DispatchId).HasDatabaseName("IX_Cancellations_Dispatch");
    }
}
