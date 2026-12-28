using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Infrastructure.Homologation;
using Unimar.Xms.Infrastructure.IntegrationTest.Support;
using Unimar.Xms.Infrastructure.Persistence;
using Unimar.Xms.Infrastructure.Persistence.Entities;

namespace Unimar.Xms.Infrastructure.IntegrationTest;

/// <summary>
/// La proyección de lugares de MDM por su id (D-011) contra SQL Server real, desde el estado de la empresa que publica MDM hasta la búsqueda:
/// dos empresas con el mismo código no se pisan, las filas que solo tienen código siguen valiendo y la migración no toca los datos.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class LugaresDeMdmSqlServerTest(SqlServerFixture fixture)
{
    private const string PreviousMigration = "20261210195645_AgregarMapeosClienteTransportistaOrt06";

    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private void RequireSqlServer() => Assert.SkipUnless(fixture.IsAvailable, fixture.UnavailableReason);

    /// <summary>Un cliente con una planta; el código es distinto en cada prueba porque comparten la base.</summary>
    private sealed record Customer(string Name, string PlantCode)
    {
        public Guid Id { get; } = Guid.NewGuid();

        public Guid PlantId { get; } = Guid.NewGuid();

        public string Address => $"Av. {Name} 1, Piura";

        public LocationQuery Query => new(PlantCode, PlantId);

        public MdmPartyState State(string status = "Active") => new()
        {
            MdmReferenceId = Id, Code = $"{PlantCode}-{Name}", Name = Name, Status = "Active",
            Establishments =
            [
                new MdmEstablishment
                {
                    MdmReferenceId = Guid.NewGuid(), Code = "0000", IsPrincipal = true, IsActive = true,
                    Address = new MdmAddress { Line1 = $"Av. {Name} 1", District = "Piura", Ubigeo = "200101" },
                    FillingSites = [new MdmFillingSite { MdmReferenceId = PlantId, Code = PlantCode, Name = $"Planta {Name}", Status = status }],
                },
            ],
        };
    }

    private static string NewCode() => $"P-{Guid.NewGuid():N}"[..12];

    private async Task ProjectAsync(params MdmPartyState[] states)
    {
        foreach (var state in states)
        {
            await using var db = fixture.CreateContext();
            await new MdmPartyLocationsHandler(new EfLocationProjectionStore(db, TimeProvider.System), TimeProvider.System).HandleAsync(state, null!, Cancel);
        }
    }

    private async Task SeedAsync(LocationEntry row)
    {
        await using var db = fixture.CreateContext();
        db.Locations.Add(row);
        await db.SaveChangesAsync(Cancel);
    }

    private static LocationEntry Row(string code, string name, string? erp = null) =>
        new() { PlaceCode = code, Name = name, Address = $"Dirección de {name}", Ubigeo = "200501", ErpCode = erp, UpdatedAt = DateTimeOffset.UtcNow };

    private async Task<LocationMatch> FindAsync(LocationQuery place)
    {
        await using var provider = new ServiceCollection()
            .AddDbContext<XmsDbContext>(options => options.UseSqlServer(fixture.ConnectionString, XmsDbContext.ConfigureSqlServer))
            .BuildServiceProvider();
        return (await new EfLocationDirectory(provider.GetRequiredService<IServiceScopeFactory>()).ResolveAsync([place], Cancel))[place];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dos_empresas_con_el_mismo_codigo_de_planta_conservan_cada_una_su_direccion_en_cualquier_orden_de_llegada(bool reversed)
    {
        RequireSqlServer();
        var code = NewCode();
        var (norte, sur) = (new Customer("Norte", code), new Customer("Sur", code));

        await ProjectAsync(reversed ? [sur.State(), norte.State()] : [norte.State(), sur.State()]);

        (await FindAsync(norte.Query)).Detail!.Address.Should().Be(norte.Address);
        (await FindAsync(sur.Query)).Detail!.Address.Should().Be(sur.Address);
        (await FindAsync(new(code))).Outcome.Should().Be(LocationOutcome.Ambiguous, "sin id no hay con qué elegir");
    }

    [Fact]
    public async Task Sin_id_un_codigo_de_una_sola_empresa_se_resuelve_como_antes_y_repetir_el_mensaje_no_duplica()
    {
        RequireSqlServer();
        var norte = new Customer("Norte", NewCode());

        await ProjectAsync(norte.State(), norte.State());

        (await FindAsync(new(norte.PlantCode))).Detail!.Address.Should().Be(norte.Address);
        await using var db = fixture.CreateContext();
        (await db.MdmLocations.CountAsync(l => l.PlaceCode == norte.PlantCode, Cancel)).Should().Be(1);
    }

    [Fact]
    public async Task Un_id_que_aun_no_llega_de_MDM_no_toma_la_direccion_de_otra_empresa_y_al_llegar_se_resuelve()
    {
        RequireSqlServer();
        var code = NewCode();
        var (norte, sur) = (new Customer("Norte", code), new Customer("Sur", code));

        await ProjectAsync(sur.State());
        (await FindAsync(norte.Query)).Should().Be(new LocationMatch(LocationOutcome.CodeOfAnotherPlace));

        await ProjectAsync(norte.State());
        (await FindAsync(norte.Query)).Detail!.Address.Should().Be(norte.Address);
    }

    [Fact]
    public async Task Una_planta_dada_de_baja_no_se_resuelve_con_la_vigente_de_otra_empresa()
    {
        RequireSqlServer();
        var code = NewCode();
        var (norte, sur) = (new Customer("Norte", code), new Customer("Sur", code));

        await ProjectAsync(norte.State("Closed"), sur.State());

        (await FindAsync(norte.Query)).Outcome.Should().Be(LocationOutcome.Missing);
    }

    [Fact]
    public async Task Una_fila_sembrada_a_mano_sin_id_se_resuelve_por_su_codigo_con_id_y_sin_id()
    {
        RequireSqlServer();
        var code = NewCode();
        await SeedAsync(Row(code, "Terminal", "TER01"));

        (await FindAsync(new(code))).Detail!.ErpCode.Should().Be("TER01");
        (await FindAsync(new(code, Guid.NewGuid()))).Detail!.Name.Should().Be("Terminal");
    }

    [Fact]
    public async Task Una_fila_anterior_sin_id_vale_por_codigo_hasta_que_MDM_la_reenvia_y_conserva_su_codigo_ERP()
    {
        RequireSqlServer();
        var norte = new Customer("Norte", NewCode());
        await SeedAsync(Row(norte.PlantCode, "Planta anterior", "ERP-9"));
        (await FindAsync(norte.Query)).Detail!.Name.Should().Be("Planta anterior", "sin id proyectado, el comportamiento es el de antes");

        await ProjectAsync(norte.State());

        (await FindAsync(norte.Query)).Detail.Should().Be(new LocationDetail(norte.PlantCode, "Planta Norte", norte.Address, "200101", "0", "0", "ERP-9"));
    }

    [Fact]
    public async Task La_migracion_conserva_los_datos_la_version_anterior_sigue_escribiendo_y_se_puede_revertir()
    {
        RequireSqlServer();
        var connection = new SqlConnectionStringBuilder(fixture.ConnectionString) { InitialCatalog = "unimar_xms_actualizacion" }.ConnectionString;
        await using var db = new XmsDbContext(new DbContextOptionsBuilder<XmsDbContext>().UseSqlServer(connection, XmsDbContext.ConfigureSqlServer).Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration, Cancel);
        db.Locations.AddRange(Row("TERMINAL", "Terminal sembrado", "TER01"), Row("PLANTA", "Planta proyectada"));
        await db.SaveChangesAsync(Cancel);
        var before = await db.Locations.AsNoTracking().OrderBy(l => l.PlaceCode).ToListAsync(Cancel);

        try
        {
            await migrator.MigrateAsync(cancellationToken: Cancel);
            (await db.Locations.AsNoTracking().OrderBy(l => l.PlaceCode).ToListAsync(Cancel)).Should().BeEquivalentTo(before);
            (await db.MdmLocations.CountAsync(Cancel)).Should().Be(0, "los ids llegan al releer el topic, no se inventan");

            // La imagen anterior solo conoce Locations: actualiza y crea filas ahí, sin la tabla nueva.
            (await db.Database.ExecuteSqlRawAsync("""
                UPDATE [xms_homologation].[Locations] SET [Name] = N'Planta actualizada' WHERE [PlaceCode] = N'PLANTA';
                INSERT INTO [xms_homologation].[Locations] ([PlaceCode], [Name], [Address], [Ubigeo], [Latitude], [Longitude], [ErpCode], [Active], [UpdatedAt])
                VALUES (N'NUEVA', N'Planta nueva', N'Av. Nueva 1', '200101', '0', '0', NULL, 1, SYSDATETIMEOFFSET());
                """, Cancel)).Should().Be(2);

            await migrator.MigrateAsync(PreviousMigration, Cancel);
            (await db.Locations.AsNoTracking().CountAsync(Cancel)).Should().Be(3, "revertir solo quita la tabla nueva");
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }
}
