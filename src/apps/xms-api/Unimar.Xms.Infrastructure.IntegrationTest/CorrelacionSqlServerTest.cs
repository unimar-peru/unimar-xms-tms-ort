using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;
using Unimar.Xms.Infrastructure.IntegrationTest.Support;

namespace Unimar.Xms.Infrastructure.IntegrationTest;

/// <summary>La tabla de correlación contra SQL Server real: ida y vuelta de los valores, unicidad y filtro por prefijo.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class CorrelacionSqlServerTest(SqlServerFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 9, 0, 0, TimeSpan.Zero);

    private void RequireSqlServer() => Assert.SkipUnless(fixture.IsAvailable, fixture.UnavailableReason);

    private static OrderReceipt Receipt(string code, string order, long version) => new(
        AdapterCode.Parse(code),
        OrderId.Create(order).Value,
        OrderVersion.Create(version).Value,
        TransactionId.Create("TX-2026-ABCDEFGH").Value,
        ErpCodigo.Create("ERP-" + order).Value);

    [Fact]
    public async Task Una_correlacion_aceptada_vuelve_con_todos_sus_valores()
    {
        RequireSqlServer();
        var order = $"ORD-{Guid.NewGuid():N}";
        await using (var db = fixture.CreateContext())
        {
            var row = OrderCorrelation.Open(Receipt("ECO-TST-00", order, 3), Now);
            row.Accept("ORT-123", Now.AddSeconds(2));
            db.Correlations.Add(row);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = fixture.CreateContext();
        var loaded = await read.Correlations.AsNoTracking().SingleAsync(c => c.OrderId == OrderId.Create(order).Value, TestContext.Current.CancellationToken);

        loaded.Adapter.ToString().Should().Be("ECO-TST-00");
        loaded.LastVersion.Value.Should().Be(3);
        loaded.Status.Should().Be(CorrelationStatus.Accepted);
        loaded.OrtNumber.Should().Be("ORT-123");
        loaded.ErpCodigo!.Value.Should().Be("ERP-" + order);
        loaded.TransactionId.Value.Should().Be("TX-2026-ABCDEFGH");
        loaded.UpdatedAt.Should().Be(Now.AddSeconds(2));
    }

    [Fact]
    public async Task La_misma_orden_en_el_mismo_adaptador_no_se_inserta_dos_veces()
    {
        RequireSqlServer();
        var order = $"ORD-{Guid.NewGuid():N}";
        await using var db = fixture.CreateContext();
        db.Correlations.Add(OrderCorrelation.Open(Receipt("ECO-TST-00", order, 1), Now));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await using var other = fixture.CreateContext();
        other.Correlations.Add(OrderCorrelation.Open(Receipt("ECO-TST-00", order, 1), Now));
        var run = () => other.SaveChangesAsync(TestContext.Current.CancellationToken);

        await run.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task La_misma_orden_en_otro_adaptador_es_otra_correlacion()
    {
        RequireSqlServer();
        var order = $"ORD-{Guid.NewGuid():N}";
        await using var db = fixture.CreateContext();
        db.Correlations.Add(OrderCorrelation.Open(Receipt("ECO-TST-00", order, 1), Now));
        db.Correlations.Add(OrderCorrelation.Open(Receipt("LGW-ORT-06", order, 1), Now));

        var saved = await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        saved.Should().Be(2);
    }

    [Fact]
    public async Task El_rastro_se_filtra_por_codigo_exacto_por_familia_y_por_sistema()
    {
        RequireSqlServer();
        var order = $"ORD-{Guid.NewGuid():N}";
        await using var db = fixture.CreateContext();
        db.Correlations.Add(OrderCorrelation.Open(Receipt("LGW-ORT-06", order, 1), Now));
        db.Correlations.Add(OrderCorrelation.Open(Receipt("LGW-ORT-07", order, 1), Now));
        db.Correlations.Add(OrderCorrelation.Open(Receipt("LGW-CLI-01", order, 1), Now));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var orderId = OrderId.Create(order).Value;
        var ct = TestContext.Current.CancellationToken;

        var exact = await db.Correlations.CountAsync(c => c.OrderId == orderId && c.Adapter == AdapterCode.Parse("LGW-ORT-06"), ct);
        var family = await db.Correlations.CountAsync(c => c.OrderId == orderId && EF.Property<string>(c, "AdapterFamily") == "LGW-ORT", ct);
        var system = await db.Correlations.CountAsync(c => c.OrderId == orderId && EF.Property<string>(c, "AdapterSystem") == "LGW", ct);

        exact.Should().Be(1);
        family.Should().Be(2);
        system.Should().Be(3);
    }

    [Fact]
    public async Task Dos_escritores_sobre_la_misma_fila_no_se_pisan()
    {
        RequireSqlServer();
        var order = $"ORD-{Guid.NewGuid():N}";
        await using (var seed = fixture.CreateContext())
        {
            seed.Correlations.Add(OrderCorrelation.Open(Receipt("ECO-TST-00", order, 1), Now));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var orderId = OrderId.Create(order).Value;
        await using var first = fixture.CreateContext();
        await using var second = fixture.CreateContext();
        var a = await first.Correlations.SingleAsync(c => c.OrderId == orderId, TestContext.Current.CancellationToken);
        var b = await second.Correlations.SingleAsync(c => c.OrderId == orderId, TestContext.Current.CancellationToken);
        a.Receive(Receipt("ECO-TST-00", order, 2), Now);
        b.Receive(Receipt("ECO-TST-00", order, 3), Now);
        await first.SaveChangesAsync(TestContext.Current.CancellationToken);

        var run = () => second.SaveChangesAsync(TestContext.Current.CancellationToken);

        await run.Should().ThrowAsync<DbUpdateConcurrencyException>();
    }
}
