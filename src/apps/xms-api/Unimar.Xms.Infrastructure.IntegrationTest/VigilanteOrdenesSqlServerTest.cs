using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;
using Unimar.Xms.Infrastructure.IntegrationTest.Support;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure.IntegrationTest;

/// <summary>El vigilante de órdenes huérfanas (D-028) contra SQL Server real: qué lee, en qué orden y que no cambia nada.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class VigilanteOrdenesSqlServerTest(SqlServerFixture fixture)
{
    private static readonly TransactionId Tx = TransactionId.Create("TX-2026-ABCDEFGH").Value;

    private void RequireSqlServer() => Assert.SkipUnless(fixture.IsAvailable, fixture.UnavailableReason);

    private static OrderCorrelation Row(AdapterCode adapter, string order, TimeSpan age)
    {
        var receipt = new OrderReceipt(adapter, OrderId.Create(order).Value, OrderVersion.Create(1).Value, Tx, ErpCodigo.Create("ERP-" + order).Value);
        return OrderCorrelation.Open(receipt, DateTimeOffset.UtcNow - age);
    }

    private async Task SeedAsync(params OrderCorrelation[] rows)
    {
        await using var db = fixture.CreateContext();
        db.Correlations.AddRange(rows);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<StaleOrderPage> FindAsync(AdapterCode adapter, TimeSpan maxAge, int limit)
    {
        await using var db = fixture.CreateContext();
        return await new EfStaleOrderReader(db, TimeProvider.System).FindAsync(new StaleOrderQuery(adapter, maxAge, limit), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Solo_trae_las_ordenes_en_curso_del_adaptador_mas_viejas_que_el_umbral_las_mas_antiguas_primero()
    {
        RequireSqlServer();
        var adapter = AdapterCode.Parse("ZZZ-TST-81");
        var other = AdapterCode.Parse("ZZZ-TST-82");
        var prefix = $"ORD-{Guid.NewGuid():N}"[..18];
        var accepted = Row(adapter, prefix + "-ACC", TimeSpan.FromHours(5));
        accepted.Accept("ORT-1", DateTimeOffset.UtcNow - TimeSpan.FromHours(5));
        var rejected = Row(adapter, prefix + "-REJ", TimeSpan.FromHours(5));
        rejected.Reject("x.rechazo", DateTimeOffset.UtcNow - TimeSpan.FromHours(5));
        await SeedAsync(
            Row(adapter, prefix + "-OLD", TimeSpan.FromHours(3)),
            Row(adapter, prefix + "-MID", TimeSpan.FromHours(1)),
            Row(adapter, prefix + "-NEW", TimeSpan.FromMinutes(1)),
            accepted,
            rejected,
            Row(other, prefix + "-OTH", TimeSpan.FromHours(9)));

        var page = await FindAsync(adapter, TimeSpan.FromMinutes(15), limit: 50);

        page.Total.Should().Be(2);
        page.Orders.Select(o => o.OrderId.Value).Should().Equal(prefix + "-OLD", prefix + "-MID");
        page.Orders[0].TransactionId.Should().Be(Tx);
        page.Orders[0].Version.Value.Should().Be(1);
        page.Orders[0].Adapter.Should().Be(adapter);
    }

    [Fact]
    public async Task El_total_cuenta_todas_aunque_el_tope_traiga_solo_las_mas_antiguas_y_sin_huerfanas_es_vacio()
    {
        RequireSqlServer();
        var adapter = AdapterCode.Parse("ZZZ-TST-83");
        var prefix = $"ORD-{Guid.NewGuid():N}"[..18];
        await SeedAsync([.. Enumerable.Range(0, 5).Select(i => Row(adapter, $"{prefix}-{i}", TimeSpan.FromHours(10 - i)))]);

        var capped = await FindAsync(adapter, TimeSpan.FromMinutes(15), limit: 2);
        var none = await FindAsync(adapter, TimeSpan.FromDays(30), limit: 2);

        capped.Total.Should().Be(5);
        capped.Orders.Select(o => o.OrderId.Value).Should().Equal($"{prefix}-0", $"{prefix}-1");
        none.Total.Should().Be(0);
        none.Orders.Should().BeEmpty();
    }

    [Fact]
    public async Task Detectar_no_cambia_la_correlacion_ni_la_reprocesa_y_la_pasada_deja_el_aviso_una_sola_vez()
    {
        RequireSqlServer();
        var adapter = AdapterCode.Parse("ZZZ-TST-84");
        var order = $"ORD-{Guid.NewGuid():N}";
        await SeedAsync(Row(adapter, order, TimeSpan.FromHours(2)));
        await using var db = fixture.CreateContext();
        var monitor = new StaleOrderMonitor();
        var sweeper = new StaleOrderSweeper(new EfStaleOrderReader(db, TimeProvider.System), monitor, NullLogger<StaleOrderSweeper>.Instance);
        var query = new StaleOrderQuery(adapter, TimeSpan.FromMinutes(15), 50);

        var first = await sweeper.SweepAsync(query, TestContext.Current.CancellationToken);
        var second = await sweeper.SweepAsync(query, TestContext.Current.CancellationToken);

        first.Should().Be(1);
        second.Should().Be(1);
        monitor.TotalOf(adapter).Should().Be(1);
        var after = await FindAsync(adapter, TimeSpan.FromMinutes(15), 50);
        after.Orders.Should().ContainSingle().Which.Since.Should().BeBefore(DateTimeOffset.UtcNow - TimeSpan.FromHours(1), "no se tocó: sigue «en curso» con su fecha original");
    }

    [Fact]
    public void El_vigilante_se_registra_como_servicio_de_fondo_con_el_lector_de_la_base()
    {
        RequireSqlServer();
        using var provider = XmsTestProcess.Build(fixture.ConnectionString, new FakeThirdParty());

        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<IStaleOrderReader>().Should().BeOfType<EfStaleOrderReader>();
        provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>().Should().Contain(s => s.GetType().Name == "StaleOrderWatchdog");
    }
}
