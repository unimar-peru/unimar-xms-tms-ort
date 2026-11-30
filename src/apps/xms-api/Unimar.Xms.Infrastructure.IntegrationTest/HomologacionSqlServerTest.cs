using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Infrastructure.Homologation;
using Unimar.Xms.Infrastructure.IntegrationTest.Support;
using Unimar.Xms.Infrastructure.Persistence;
using Unimar.Xms.Infrastructure.Persistence.Entities;

namespace Unimar.Xms.Infrastructure.IntegrationTest;

/// <summary>
/// Las tablas de equivalencia y la proyección de lugares (D-011) contra SQL Server real, cargadas con las mismas semillas que usan
/// <c>scripts/dev-infra</c> y el E2E: consulta por lote, solo lo vigente, comparación exacta y datos exactos de ida y vuelta.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class HomologacionSqlServerTest(SqlServerFixture fixture)
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private static readonly AdapterCode Lgw = AdapterCode.Parse("LGW-ORT-06");

    private void RequireSqlServer() => Assert.SkipUnless(fixture.IsAvailable, fixture.UnavailableReason);

    private async Task SeedAsync()
    {
        var script = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "..", "scripts", "dev-infra", "semillas", "lgw-ort06-homologacion.sql"));
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync(await File.ReadAllTextAsync(script, Cancel), Cancel);
    }

    private ServiceProvider Provider() => new ServiceCollection()
        .AddDbContext<XmsDbContext>(options => options.UseSqlServer(fixture.ConnectionString, XmsDbContext.ConfigureSqlServer))
        .BuildServiceProvider();

    [Fact]
    public async Task Las_semillas_son_idempotentes_y_cubren_todos_los_catalogos()
    {
        RequireSqlServer();
        await SeedAsync();
        await SeedAsync();

        await using var db = fixture.CreateContext();
        var kinds = await db.Equivalences.Where(e => e.AdapterCode == "LGW-ORT-06").Select(e => e.Kind).Distinct().ToListAsync(Cancel);

        kinds.Should().BeEquivalentTo("CargoType", "CargoCategory", "ServiceType", "Unit", "CostCenter");
        (await db.Equivalences.CountAsync(e => e.AdapterCode == "LGW-ORT-06" && e.SilCode == "SECA", Cancel)).Should().Be(1, "ejecutar dos veces no duplica");
    }

    [Fact]
    public async Task Una_consulta_por_lote_devuelve_las_equivalencias_vigentes_de_cada_catalogo()
    {
        RequireSqlServer();
        await SeedAsync();
        await using var provider = Provider();
        var catalog = new EfEquivalenceCatalog(provider.GetRequiredService<IServiceScopeFactory>());

        var set = await catalog.ResolveAsync(Lgw, [
            new EquivalenceRequest(EquivalenceKind.CargoType, "REFRIGERADA"),
            new EquivalenceRequest(EquivalenceKind.CargoCategory, "AGRO"),
            new EquivalenceRequest(EquivalenceKind.ServiceType, "EXPO"),
            new EquivalenceRequest(EquivalenceKind.Unit, "CONTENEDOR"),
            new EquivalenceRequest(EquivalenceKind.CostCenter, "CALLAO"),
        ], Cancel);

        set.Find(EquivalenceKind.CargoType, "REFRIGERADA").Should().Be(new Equivalence("REFRIGERADA", "TC-REEFER", "Refrigerada"));
        set.Find(EquivalenceKind.ServiceType, "EXPO")!.TargetName.Should().Be("Exportación FCL", "los acentos hacen ida y vuelta exactos");
        set.Find(EquivalenceKind.CostCenter, "CALLAO")!.TargetCode.Should().Be("CC-CALLAO");
        set.Find(EquivalenceKind.Unit, "CONTENEDOR")!.TargetName.Should().Be("Contenedor");
        set.Find(EquivalenceKind.CargoCategory, "AGRO")!.TargetCode.Should().Be("CAT-AGRO");
    }

    [Fact]
    public async Task Lo_dado_de_baja_lo_de_otro_adaptador_el_otro_catalogo_y_otras_mayusculas_no_tienen_equivalencia()
    {
        RequireSqlServer();
        await SeedAsync();
        await using var provider = Provider();
        var catalog = new EfEquivalenceCatalog(provider.GetRequiredService<IServiceScopeFactory>());

        var inactive = await catalog.ResolveAsync(Lgw, [new EquivalenceRequest(EquivalenceKind.CargoType, "OBSOLETA")], Cancel);
        var otherAdapter = await catalog.ResolveAsync(AdapterCode.Parse("ECO-TST-00"), [new EquivalenceRequest(EquivalenceKind.CargoType, "SECA")], Cancel);
        var otherKind = await catalog.ResolveAsync(Lgw, [new EquivalenceRequest(EquivalenceKind.CostCenter, "SECA")], Cancel);
        var otherCase = await catalog.ResolveAsync(Lgw, [new EquivalenceRequest(EquivalenceKind.CargoType, "seca")], Cancel);

        inactive.Find(EquivalenceKind.CargoType, "OBSOLETA").Should().BeNull();
        otherAdapter.Find(EquivalenceKind.CargoType, "SECA").Should().BeNull();
        otherKind.Find(EquivalenceKind.CostCenter, "SECA").Should().BeNull();
        otherCase.Find(EquivalenceKind.CargoType, "seca").Should().BeNull("los códigos se comparan exactos");
    }

    [Fact]
    public async Task Una_equivalencia_repetida_por_adaptador_catalogo_y_codigo_viola_la_unicidad()
    {
        RequireSqlServer();
        await SeedAsync();
        await using var db = fixture.CreateContext();
        db.Equivalences.Add(new EquivalenceEntry { Id = Guid.NewGuid(), AdapterCode = "LGW-ORT-06", Kind = "CargoType", SilCode = "SECA", TargetCode = "X", TargetName = "X", UpdatedAt = DateTimeOffset.UtcNow });

        var act = () => db.SaveChangesAsync(Cancel);

        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Los_lugares_vigentes_vuelven_con_nombre_y_direccion_exactos_y_los_dados_de_baja_no()
    {
        RequireSqlServer();
        await SeedAsync();
        await using var provider = Provider();
        var directory = new EfLocationDirectory(provider.GetRequiredService<IServiceScopeFactory>());

        var places = await directory.ResolveAsync(["PLA-AGRO-01", "TER-APM-01", "DEP-BAJA-01", "NO-EXISTE"], Cancel);

        places.Should().ContainKeys("PLA-AGRO-01", "TER-APM-01").And.NotContainKeys("DEP-BAJA-01", "NO-EXISTE");
        places["PLA-AGRO-01"].Should().Be(new LocationDetail("PLA-AGRO-01", "PLANTA AGRO SUR", "Km 12 Panamericana Sur, Lurín", "150119", "-12.2801", "-76.8801", null));
        places["TER-APM-01"].ErpCode.Should().Be("TER01");
    }
}
