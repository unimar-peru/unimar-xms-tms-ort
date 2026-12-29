using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Unimar.Shells.Net.Messaging;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure.Test.Persistence;

public sealed class ModeloTest
{
    private static readonly Microsoft.EntityFrameworkCore.Metadata.IEntityType Correlation =
        TestHost.Context().Model.FindEntityType(typeof(OrderCorrelation))!;

    [Fact]
    public void La_correlacion_vive_en_su_esquema_y_la_mensajeria_en_el_suyo_sin_claves_foraneas()
    {
        var model = TestHost.Context().Model;

        Correlation.GetSchema().Should().Be("xms_correlation");
        Correlation.GetTableName().Should().Be("OrderCorrelations");
        model.FindEntityType(typeof(OutboxMessageRecord))!.GetSchema().Should().Be("xms_messaging");
        model.FindEntityType(typeof(InboxMessageRecord))!.GetSchema().Should().Be("xms_messaging");
        model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()).Should().BeEmpty("el esquema es por contexto (UMS-087)");
    }

    [Fact]
    public void Una_fila_por_adaptador_y_orden_con_indices_para_el_rastro()
    {
        var indexes = Correlation.GetIndexes().ToDictionary(i => i.GetDatabaseName()!);

        indexes["UX_OrderCorrelations_Adapter_Order"].IsUnique.Should().BeTrue();
        indexes["UX_OrderCorrelations_Adapter_Order"].Properties.Select(p => p.Name).Should().Equal("Adapter", "OrderId");
        indexes.Keys.Should().Contain(["IX_OrderCorrelations_Transaction", "IX_OrderCorrelations_Adapter_Erp", "IX_OrderCorrelations_Family"]);
    }

    [Fact]
    public void El_codigo_la_familia_y_el_sistema_del_adaptador_son_columnas_de_la_correlacion()
    {
        Correlation.FindProperty("Adapter")!.GetColumnName().Should().Be("AdapterCode");
        Correlation.FindProperty("AdapterFamily")!.GetComputedColumnSql().Should().Contain("LEFT");
        Correlation.FindProperty("AdapterSystem")!.GetComputedColumnSql().Should().Contain("CHARINDEX");
    }

    [Fact]
    public void Hay_control_de_concurrencia_por_version_de_fila()
    {
        Correlation.FindProperty("RowVersion")!.IsConcurrencyToken.Should().BeTrue();
    }

    [Fact]
    public void Las_migraciones_existen_en_orden_la_inicial_la_de_homologacion_la_del_indice_la_de_envios_y_anulaciones_la_de_mapeos_y_la_de_lugares_por_id()
    {
        var context = TestHost.Context();

        var migrations = context.Database.GetMigrations().ToList();

        migrations.Should().HaveCount(7);
        migrations[0].Should().EndWith("InicialCorrelacionYMensajeria");
        migrations[1].Should().EndWith("AgregarHomologacion");
        migrations[2].Should().EndWith("AgregarIndiceOrdenesEnCurso");
        migrations[3].Should().EndWith("AgregarEnviosYAnulaciones");
        migrations[4].Should().EndWith("AgregarClienteDeLaAnulacion");
        migrations[5].Should().EndWith("AgregarMapeosClienteTransportistaOrt06");
        migrations[6].Should().EndWith("AgregarLugaresPorIdDeMdm");
    }

    [Theory]
    [InlineData(typeof(Unimar.Xms.Infrastructure.Persistence.Entities.Ort06CustomerMappingEntry), "Sil_Logaware_Clientes")]
    [InlineData(typeof(Unimar.Xms.Infrastructure.Persistence.Entities.Ort06CarrierMappingEntry), "Sil_Logaware_Transportistas")]
    public void Cada_mapeo_de_tercero_es_una_tabla_propia_del_adaptador_con_codigo_y_RUC_de_SIL_unicos_y_opcionales(Type entity, string table)
    {
        var model = TestHost.Context().GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model;

        var mapping = model.FindEntityType(entity)!;

        mapping.GetSchema().Should().Be("xms_lgw_ort06", "D-061: una tabla por mapeo en el esquema del adaptador");
        mapping.GetTableName().Should().Be(table);
        mapping.FindPrimaryKey()!.Properties.Select(p => p.Name).Should().Equal("Id");
        var code = mapping.FindProperty("SilCode")!;
        code.GetMaxLength().Should().Be(64);
        code.IsUnicode().Should().BeFalse();
        code.IsNullable.Should().BeTrue("una fila puede tener solo el RUC de SIL");
        code.GetCollation().Should().Be("Latin1_General_100_BIN2", "los códigos se comparan exactos");
        var taxId = mapping.FindProperty("SilTaxId")!;
        taxId.GetMaxLength().Should().Be(20);
        taxId.IsNullable.Should().BeTrue("una fila puede tener solo el código SIL");
        mapping.GetIndexes().Should().Contain(i => i.IsUnique && i.Properties.Single().Name == "SilCode" && i.GetFilter() == "[SilCode] IS NOT NULL");
        mapping.GetIndexes().Should().Contain(i => i.IsUnique && i.Properties.Single().Name == "SilTaxId" && i.GetFilter() == "[SilTaxId] IS NOT NULL");
        mapping.GetCheckConstraints().Should().ContainSingle().Which.Sql.Should().Be("[SilCode] IS NOT NULL OR [SilTaxId] IS NOT NULL");
        mapping.FindProperty("TargetDocument")!.GetMaxLength().Should().Be(20, "lo que admite *DctoIdentidadNumero en ORT-06");
        mapping.FindProperty("TargetErpCode")!.IsNullable.Should().BeTrue();
        mapping.GetForeignKeys().Should().BeEmpty();
    }

    [Fact]
    public void Los_envios_y_las_anulaciones_viven_en_el_esquema_de_correlacion_sin_claves_foraneas()
    {
        var context = TestHost.Context();

        foreach (var type in new[] { typeof(Domain.Correlation.DispatchRecord), typeof(Domain.Correlation.CancellationRecord) })
        {
            var entity = context.Model.FindEntityType(type)!;
            entity.GetSchema().Should().Be(XmsSchemas.Correlation);
            entity.GetForeignKeys().Should().BeEmpty("UMS-087: dato propio de XMS, sin FK a otros contextos");
        }

        context.Model.FindEntityType(typeof(Domain.Correlation.DispatchRecord))!.FindPrimaryKey()!.Properties.Single().Name.Should().Be("DispatchId");
        context.Model.FindEntityType(typeof(Domain.Correlation.CancellationRecord))!.FindPrimaryKey()!.Properties.Single().Name.Should().Be("IdempotencyKey");
    }

    [Fact]
    public void Las_tablas_de_homologacion_viven_en_su_propio_esquema_sin_claves_foraneas()
    {
        var model = TestHost.Context().GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>().Model;

        var equivalences = model.FindEntityType(typeof(Unimar.Xms.Infrastructure.Persistence.Entities.EquivalenceEntry))!;
        var locations = model.FindEntityType(typeof(Unimar.Xms.Infrastructure.Persistence.Entities.LocationEntry))!;

        equivalences.GetSchema().Should().Be("xms_homologation");
        locations.GetSchema().Should().Be("xms_homologation");
        equivalences.GetForeignKeys().Should().BeEmpty("esquema por contexto, sin FK cruzadas (UMS-087)");
        locations.GetForeignKeys().Should().BeEmpty();
        var mdmLocations = model.FindEntityType(typeof(Unimar.Xms.Infrastructure.Persistence.Entities.MdmLocationEntry))!;
        mdmLocations.GetSchema().Should().Be("xms_homologation");
        mdmLocations.GetForeignKeys().Should().BeEmpty();
        mdmLocations.FindPrimaryKey()!.Properties.Should().ContainSingle(p => p.Name == "MdmReferenceId");
        mdmLocations.GetIndexes().Should().ContainSingle(i => !i.IsUnique, "dos empresas pueden usar el mismo código de lugar");
        equivalences.GetIndexes().Should().ContainSingle(i => i.IsUnique && i.Properties.Count == 3);
    }

    [Fact]
    public void Un_valor_mal_formado_en_la_base_no_se_materializa_como_valor_valido()
    {
        var converter = Correlation.FindProperty("LastVersion")!.GetValueConverter()!;

        converter.ConvertFromProvider(5L).Should().NotBeNull();
        FluentActions.Invoking(() => converter.ConvertFromProvider(0L)).Should().Throw<InvalidOperationException>();
    }
}
