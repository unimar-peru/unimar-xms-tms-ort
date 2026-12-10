using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Unimar.Xms.Infrastructure.Persistence.Entities;

namespace Unimar.Xms.Infrastructure.Persistence.Configurations;

/// <summary>Mapa de <c>[xms_lgw_ort06].[Sil_Logaware_Clientes]</c>: una fila por cliente de SIL, por código o por RUC, comparados exactos.</summary>
internal sealed class Ort06CustomerMappingEntryConfiguration : IEntityTypeConfiguration<Ort06CustomerMappingEntry>
{
    public void Configure(EntityTypeBuilder<Ort06CustomerMappingEntry> builder) =>
        PartyMappingColumns.Apply(builder, "Sil_Logaware_Clientes");
}

/// <summary>Mapa de <c>[xms_lgw_ort06].[Sil_Logaware_Transportistas]</c>: una fila por transportista de SIL, por código o por RUC, comparados exactos.</summary>
internal sealed class Ort06CarrierMappingEntryConfiguration : IEntityTypeConfiguration<Ort06CarrierMappingEntry>
{
    public void Configure(EntityTypeBuilder<Ort06CarrierMappingEntry> builder) =>
        PartyMappingColumns.Apply(builder, "Sil_Logaware_Transportistas");
}

/// <summary>
/// Las columnas de toda tabla de mapeo de terceros (D-061): identidad técnica; código SIL <c>varchar(64)</c> e identificador tributario de
/// SIL <c>varchar(20)</c>, ambos opcionales, con intercalación binaria (como <c>SilCode</c> de las equivalencias) y únicos entre las filas
/// que los tienen (índices filtrados); una restricción exige al menos uno de los dos. El documento del destino mide lo que admite
/// <c>*DctoIdentidadNumero</c> (20).
/// </summary>
internal static class PartyMappingColumns
{
    private const string BinaryCollation = "Latin1_General_100_BIN2";
    private const string SilCode = nameof(IPartyMappingEntry.SilCode);
    private const string SilTaxId = nameof(IPartyMappingEntry.SilTaxId);

    public static void Apply<TEntry>(EntityTypeBuilder<TEntry> builder, string table)
        where TEntry : class, IPartyMappingEntry
    {
        // Por nombre de columna y no por expresión: el ayudante es genérico sobre la interfaz y cada tabla es su propio tipo de entidad.
        builder.ToTable(table, XmsSchemas.Ort06Adapter, t => t.HasCheckConstraint($"CK_{table}_Llave", $"[{SilCode}] IS NOT NULL OR [{SilTaxId}] IS NOT NULL"));
        builder.Property<int>(nameof(Ort06CustomerMappingEntry.Id)).UseIdentityColumn();
        builder.HasKey(nameof(Ort06CustomerMappingEntry.Id));
        builder.Property<string?>(SilCode).HasMaxLength(64).IsUnicode(false).UseCollation(BinaryCollation);
        builder.Property<string?>(SilTaxId).HasMaxLength(20).IsUnicode(false).UseCollation(BinaryCollation);
        builder.Property<string>(nameof(IPartyMappingEntry.TargetDocument)).HasMaxLength(20).IsUnicode(false).IsRequired();
        builder.Property<string?>(nameof(Ort06CustomerMappingEntry.TargetErpCode)).HasMaxLength(64).IsUnicode(false);
        builder.Property<string>(nameof(IPartyMappingEntry.TargetName)).HasMaxLength(200).IsRequired();
        builder.Property<bool>(nameof(IPartyMappingEntry.Active)).IsRequired();
        builder.Property<DateTimeOffset>(nameof(Ort06CustomerMappingEntry.UpdatedAt)).IsRequired();
        builder.HasIndex(SilCode).IsUnique().HasFilter($"[{SilCode}] IS NOT NULL").HasDatabaseName($"UX_{table}_{SilCode}");
        builder.HasIndex(SilTaxId).IsUnique().HasFilter($"[{SilTaxId}] IS NOT NULL").HasDatabaseName($"UX_{table}_{SilTaxId}");
    }
}
