using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Unimar.Xms.Infrastructure.IntegrationTest.Support;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure.IntegrationTest;

/// <summary>
/// La primera migración de XMS sobre una base vacía: esquema por contexto, sin FK entre esquemas (UMS-087), columnas calculadas del
/// adaptador y el migrador idempotente.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class MigracionTest(SqlServerFixture fixture)
{
    private void RequireSqlServer() => Assert.SkipUnless(fixture.IsAvailable, fixture.UnavailableReason);

    private async Task<List<string>> QueryAsync(string sql)
    {
        await using var db = fixture.CreateContext();
        return await db.Database.SqlQueryRaw<string>(sql).ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Crea_la_correlacion_la_homologacion_y_la_mensajeria_cada_una_en_su_esquema()
    {
        RequireSqlServer();

        var tables = await QueryAsync("SELECT CONCAT(s.name, '.', t.name) AS Value FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id");

        tables.Should().BeEquivalentTo(
            "xms_correlation.OrderCorrelations", "xms_correlation.Dispatches", "xms_correlation.Cancellations", "xms_messaging.InboxMessages", "xms_messaging.OutboxMessages", "xms_messaging.__EFMigrationsHistory",
            "xms_homologation.Equivalences", "xms_homologation.Locations", "xms_homologation.MdmLocations",
            "xms_lgw_ort06.Sil_Logaware_Clientes", "xms_lgw_ort06.Sil_Logaware_Transportistas");
    }

    [Fact]
    public async Task Ninguna_clave_foranea_cruza_de_esquema()
    {
        RequireSqlServer();

        (await QueryAsync("SELECT fk.name AS Value FROM sys.foreign_keys fk")).Should().BeEmpty("el esquema es por contexto (UMS-087)");
    }

    [Fact]
    public async Task La_correlacion_tiene_el_indice_unico_por_adaptador_y_orden_y_las_columnas_del_adaptador()
    {
        RequireSqlServer();

        var unique = await QueryAsync("SELECT i.name AS Value FROM sys.indexes i JOIN sys.tables t ON t.object_id = i.object_id WHERE t.name = 'OrderCorrelations' AND i.is_unique = 1 AND i.is_primary_key = 0");
        var columns = await QueryAsync("SELECT c.name AS Value FROM sys.columns c JOIN sys.tables t ON t.object_id = c.object_id WHERE t.name = 'OrderCorrelations' AND c.is_computed = 1");

        unique.Should().ContainSingle().Which.Should().Be("UX_OrderCorrelations_Adapter_Order");
        columns.Should().BeEquivalentTo("AdapterFamily", "AdapterSystem");
    }

    [Fact]
    public async Task Repetir_el_migrador_no_cambia_nada()
    {
        RequireSqlServer();
        await using var db = fixture.CreateContext();

        var applied = await XmsDatabaseMigrator.MigrateAsync(db, TestContext.Current.CancellationToken);

        applied.Should().Be(0);
        (await db.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken)).Should().BeEmpty();
    }
}
