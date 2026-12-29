using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Unimar.Xms.Infrastructure.Persistence.Entities;

namespace Unimar.Xms.Infrastructure.Persistence.Configurations;

/// <summary>Mapa de <c>[xms_homologation].[Equivalences]</c>: única por (adaptador, catálogo, código SIL); los códigos se comparan exactos.</summary>
internal sealed class EquivalenceEntryConfiguration : IEntityTypeConfiguration<EquivalenceEntry>
{
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    public void Configure(EntityTypeBuilder<EquivalenceEntry> builder)
    {
        builder.ToTable("Equivalences", XmsSchemas.Homologation);
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.AdapterCode).HasMaxLength(16).IsUnicode(false).IsRequired();
        builder.Property(e => e.Kind).HasMaxLength(32).IsUnicode(false).IsRequired();
        builder.Property(e => e.SilCode).HasMaxLength(64).UseCollation(BinaryCollation).IsRequired();
        builder.Property(e => e.TargetCode).HasMaxLength(64).IsRequired();
        builder.Property(e => e.TargetName).HasMaxLength(128).IsRequired();
        builder.Property(e => e.Active).IsRequired();
        builder.Property(e => e.UpdatedAt).IsRequired();
        builder.HasIndex(e => new { e.AdapterCode, e.Kind, e.SilCode }).IsUnique().HasDatabaseName("UX_Equivalences_Adapter_Kind_Sil");
    }
}

/// <summary>Mapa de <c>[xms_homologation].[MdmLocations]</c>: la proyección de lugares de MDM por su id, con índice (no único) por código.</summary>
internal sealed class MdmLocationEntryConfiguration : IEntityTypeConfiguration<MdmLocationEntry>
{
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    public void Configure(EntityTypeBuilder<MdmLocationEntry> builder)
    {
        builder.ToTable("MdmLocations", XmsSchemas.Homologation);
        builder.HasKey(l => l.MdmReferenceId);
        builder.Property(l => l.MdmReferenceId).ValueGeneratedNever();
        builder.Property(l => l.OwnerReferenceId).IsRequired();
        builder.Property(l => l.PlaceCode).HasMaxLength(64).UseCollation(BinaryCollation).IsRequired();
        builder.Property(l => l.Name).HasMaxLength(200).IsRequired();
        builder.Property(l => l.Address).HasMaxLength(400).IsRequired();
        builder.Property(l => l.Ubigeo).HasMaxLength(32).IsUnicode(false).IsRequired();
        builder.Property(l => l.Latitude).HasMaxLength(32).IsUnicode(false).IsRequired();
        builder.Property(l => l.Longitude).HasMaxLength(32).IsUnicode(false).IsRequired();
        builder.Property(l => l.Active).IsRequired();
        builder.Property(l => l.UpdatedAt).IsRequired();
        builder.HasIndex(l => l.PlaceCode).HasDatabaseName("IX_MdmLocations_PlaceCode");
    }
}

/// <summary>Mapa de <c>[xms_homologation].[Locations]</c>: los lugares por código, sembrados a mano o de MDM.</summary>
internal sealed class LocationEntryConfiguration : IEntityTypeConfiguration<LocationEntry>
{
    private const string BinaryCollation = "Latin1_General_100_BIN2";

    public void Configure(EntityTypeBuilder<LocationEntry> builder)
    {
        builder.ToTable("Locations", XmsSchemas.Homologation);
        builder.HasKey(l => l.PlaceCode);
        builder.Property(l => l.PlaceCode).HasMaxLength(64).UseCollation(BinaryCollation);
        builder.Property(l => l.Name).HasMaxLength(200).IsRequired();
        builder.Property(l => l.Address).HasMaxLength(400).IsRequired();
        builder.Property(l => l.Ubigeo).HasMaxLength(32).IsUnicode(false).IsRequired();
        builder.Property(l => l.Latitude).HasMaxLength(32).IsUnicode(false).IsRequired();
        builder.Property(l => l.Longitude).HasMaxLength(32).IsUnicode(false).IsRequired();
        builder.Property(l => l.ErpCode).HasMaxLength(64);
        builder.Property(l => l.Active).IsRequired();
        builder.Property(l => l.UpdatedAt).IsRequired();
    }
}
