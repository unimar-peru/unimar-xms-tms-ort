using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Infrastructure.Homologation;
using Unimar.Xms.Infrastructure.IntegrationTest.Support;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure.IntegrationTest;

/// <summary>
/// El mapeo de cliente y transportista (D-061) contra SQL Server real, cargado con las mismas semillas que usan <c>scripts/dev-infra</c>
/// y el E2E: una tabla por mapeo, consulta por código SIL o por RUC de SIL, solo lo vigente, comparación exacta y las restricciones que
/// impiden dos filas para la misma llave o una fila sin llave.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class MapeoDeTercerosSqlServerTest(SqlServerFixture fixture)
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private static readonly PartyMappingRoute Route = new(AdapterCatalog.LogawareOrt06, PartySystems.Sil, PartySystems.Logaware);

    private void RequireSqlServer() => Assert.SkipUnless(fixture.IsAvailable, fixture.UnavailableReason);

    private async Task SeedAsync(string file = "lgw-ort06-homologacion.sql")
    {
        var script = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "..", "scripts", "dev-infra", "semillas", file));
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(script, Cancel), Cancel);
    }

    private ServiceProvider Provider() => new ServiceCollection()
        .AddDbContext<XmsDbContext>(options => options.UseSqlServer(fixture.ConnectionString, XmsDbContext.ConfigureSqlServer))
        .BuildServiceProvider();

    private static EfPartyMappings Mappings(ServiceProvider provider) => new(provider.GetRequiredService<IServiceScopeFactory>(), PartyMappingTables.Default);

    private static PartyMappingQuery Query(PartyKind kind, PartyKeyType type, string value) => new(Route, kind, new PartyKey(type, value));

    [Fact]
    public async Task Las_semillas_son_idempotentes_y_cargan_una_tabla_por_mapeo()
    {
        RequireSqlServer();
        await SeedAsync();
        await SeedAsync();

        await using var db = fixture.CreateContext();

        (await db.Ort06CustomerMappings.CountAsync(e => e.SilCode == "CLI-0001", Cancel)).Should().Be(1, "ejecutar dos veces no duplica");
        (await db.Ort06CustomerMappings.CountAsync(e => e.SilCode == null && e.SilTaxId == "20601234565", Cancel)).Should().Be(1, "tampoco la fila solo con RUC");
        (await db.Ort06CarrierMappings.CountAsync(e => e.SilCode == "TRA-0001", Cancel)).Should().Be(1);
        (await db.Ort06CustomerMappings.CountAsync(e => e.SilCode == "TRA-0001", Cancel)).Should().Be(0, "cada tercero en su tabla");
    }

    [Fact]
    public async Task La_semilla_de_UNITST_no_lleva_a_otro_cliente_los_RUC_de_CLI_0001_ni_de_CLI_000245()
    {
        RequireSqlServer();
        await SeedAsync();
        await SeedAsync("lgw-ort06-homologacion-unitst.sql");
        await using var provider = Provider();
        var mappings = Mappings(provider);

        foreach (var (type, value) in new[]
        {
            (PartyKeyType.SilCode, "CLI-0001"), (PartyKeyType.TaxId, "20100412447"),
            (PartyKeyType.SilCode, "CLI-000245"), (PartyKeyType.TaxId, "20512345678"),
        })
        {
            (await mappings.ResolveAsync(Query(PartyKind.Customer, type, value), Cancel)).Should().BeNull($"sin fila vigente para {value} viaja el RUC de SIL");
        }

        await using var db = fixture.CreateContext();
        (await db.Ort06CustomerMappings.Where(e => e.TargetDocument == "20104420282" && e.Active).Select(e => e.SilTaxId).ToListAsync(Cancel))
            .Should().Equal(["20104420282"], "solo el propio AGROINDUSTRIAS AIB viaja a su nombre");
    }

    [Fact]
    public async Task Por_codigo_SIL_devuelve_el_documento_de_LOGAWARE_vigente()
    {
        RequireSqlServer();
        await SeedAsync();
        await using var provider = Provider();
        var mappings = Mappings(provider);

        var customer = await mappings.ResolveAsync(Query(PartyKind.Customer, PartyKeyType.SilCode, "CLI-000245"), Cancel);
        var carrier = await mappings.ResolveAsync(Query(PartyKind.Carrier, PartyKeyType.SilCode, "TRA-0002"), Cancel);

        customer.Should().Be(new PartyMapping("CLI-000245", "20512345678", "20512345671", "AGROEXPORT DEL NORTE SAC"));
        carrier.Should().Be(new PartyMapping("TRA-0002", null, "20601234565", "TRANSPORTES SOLO CODIGO SAC"));
    }

    [Fact]
    public async Task Por_RUC_de_SIL_devuelve_la_fila_de_respaldo()
    {
        RequireSqlServer();
        await SeedAsync();
        await using var provider = Provider();
        var mappings = Mappings(provider);

        var customer = await mappings.ResolveAsync(Query(PartyKind.Customer, PartyKeyType.TaxId, "20601234565"), Cancel);
        var withCode = await mappings.ResolveAsync(Query(PartyKind.Customer, PartyKeyType.TaxId, "20100412447"), Cancel);
        var carrier = await mappings.ResolveAsync(Query(PartyKind.Carrier, PartyKeyType.TaxId, "20601234565"), Cancel);

        customer!.TargetDocument.Should().Be("20512345671");
        customer.SilCode.Should().BeNull();
        withCode!.SilCode.Should().Be("CLI-0001", "una fila con código también responde por su RUC");
        carrier!.TargetDocument.Should().Be("20601234565");
    }

    [Theory]
    [InlineData(PartyKind.Customer, PartyKeyType.SilCode, "CLI-BAJA")]
    [InlineData(PartyKind.Carrier, PartyKeyType.SilCode, "TRA-BAJA")]
    [InlineData(PartyKind.Customer, PartyKeyType.SilCode, "cli-0001")]
    [InlineData(PartyKind.Customer, PartyKeyType.SilCode, "CLI-0001 ")]
    [InlineData(PartyKind.Customer, PartyKeyType.SilCode, "TRA-0001")]
    [InlineData(PartyKind.Customer, PartyKeyType.SilCode, "20100412447")]
    [InlineData(PartyKind.Customer, PartyKeyType.TaxId, "CLI-0001")]
    [InlineData(PartyKind.Carrier, PartyKeyType.TaxId, "20999999990")]
    [InlineData(PartyKind.Customer, PartyKeyType.SilCode, "")]
    public async Task Lo_dado_de_baja_otra_mayuscula_otra_tabla_u_otra_columna_no_tienen_mapeo(PartyKind kind, PartyKeyType type, string value)
    {
        RequireSqlServer();
        await SeedAsync();
        await using var provider = Provider();

        (await Mappings(provider).ResolveAsync(Query(kind, type, value), Cancel)).Should().BeNull();
    }

    [Fact]
    public async Task Una_ruta_sin_tabla_es_un_defecto_de_configuracion_y_no_un_rechazo()
    {
        await using var provider = Provider();
        var query = new PartyMappingQuery(new PartyMappingRoute(AdapterCode.Parse("SAP-FIN-01"), PartySystems.Sil, "SAP"), PartyKind.Customer, new PartyKey(PartyKeyType.SilCode, "CLI-0001"));

        await FluentActions.Awaiting(() => Mappings(provider).ResolveAsync(query, Cancel))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*SAP-FIN-01*D-061*");
    }

    [Theory]
    [InlineData("Sil_Logaware_Clientes", "'CLI-0001', NULL", "UX_Sil_Logaware_Clientes_SilCode")]
    [InlineData("Sil_Logaware_Clientes", "'CLI-OTRO', '20100412447'", "UX_Sil_Logaware_Clientes_SilTaxId")]
    [InlineData("Sil_Logaware_Transportistas", "'TRA-0001', NULL", "UX_Sil_Logaware_Transportistas_SilCode")]
    [InlineData("Sil_Logaware_Transportistas", "NULL, NULL", "CK_Sil_Logaware_Transportistas_Llave")]
    public async Task La_base_impide_dos_filas_con_la_misma_llave_y_una_fila_sin_llave(string table, string key, string constraint)
    {
        RequireSqlServer();
        await SeedAsync();
        await using var db = fixture.CreateContext();

#pragma warning disable EF1002 // Tabla y llave son constantes de la prueba, no entrada externa.
        var insert = () => db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO [xms_lgw_ort06].[{table}] (SilCode, SilTaxId, TargetDocument, TargetName, Active, UpdatedAt) VALUES ({key}, '20100412447', 'DUPLICADO', 1, SYSDATETIMEOFFSET())",
            Cancel);
#pragma warning restore EF1002

        (await insert.Should().ThrowAsync<SqlException>()).Which.Message.Should().Contain(constraint);
    }

    [Fact]
    public async Task Varias_filas_sin_codigo_o_sin_RUC_conviven_porque_los_indices_unicos_son_filtrados()
    {
        RequireSqlServer();
        await SeedAsync();
        await using var db = fixture.CreateContext();

        (await db.Ort06CustomerMappings.CountAsync(e => e.SilTaxId == null, Cancel)).Should().BeGreaterThanOrEqualTo(1);
        (await db.Ort06CarrierMappings.CountAsync(e => e.SilTaxId == null, Cancel)).Should().BeGreaterThanOrEqualTo(2, "TRA-0002 y TRA-BAJA no tienen RUC de SIL");
    }
}
