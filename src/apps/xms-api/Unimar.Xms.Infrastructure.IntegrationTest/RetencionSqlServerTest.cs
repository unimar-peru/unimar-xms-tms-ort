using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;
using Unimar.Xms.Infrastructure.IntegrationTest.Support;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure.IntegrationTest;

/// <summary>G-038: la purga borra solo los envíos y las anulaciones sin actividad desde el corte, contra SQL Server real.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class RetencionSqlServerTest(SqlServerFixture fixture)
{
    // Instantes muy anteriores a los de las demás pruebas: la purga no toca sus filas.
    private static readonly DateTimeOffset Cutoff = new(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private void RequireSqlServer() => Assert.SkipUnless(fixture.IsAvailable, fixture.UnavailableReason);

    private static DispatchRecord Dispatch(Guid id, DateTimeOffset at)
    {
        var receipt = new OrderReceipt(
            AdapterCode.Parse("ECO-TST-00"), OrderId.Create($"ORD-{id:N}").Value, OrderVersion.Create(1_000_001).Value,
            TransactionId.Create("TX-2026-ABCDEFGH").Value, ErpCodigo.Create("OS-1").Value);
        return DispatchRecord.Receive((id, receipt, at), ("ECO_TEST", Guid.NewGuid()), """{"sentOrder":{"code":"OS-1"}}""");
    }

    [Fact]
    public async Task Borra_lo_vencido_y_conserva_el_envio_con_una_anulacion_reciente()
    {
        RequireSqlServer();
        var (old, recent, oldButCancelledLater) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using (var db = fixture.CreateContext())
        {
            db.Dispatches.AddRange(Dispatch(old, Cutoff.AddDays(-10)), Dispatch(recent, Cutoff.AddDays(1)), Dispatch(oldButCancelledLater, Cutoff.AddDays(-10)));
            db.Cancellations.Add(CancellationRecord.AcceptedBy((old.ToString("D"), old, "sil-api"), "ORT-1", Cutoff.AddDays(-5)));
            db.Cancellations.Add(CancellationRecord.AcceptedBy((oldButCancelledLater.ToString("D"), oldButCancelledLater, "sil-api"), "ORT-2", Cutoff.AddDays(2)));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (var db = fixture.CreateContext())
        {
            var result = await new EfRetentionPurge(db).PurgeAsync(Cutoff, TestContext.Current.CancellationToken);
            result.Dispatches.Should().BeGreaterThanOrEqualTo(1);
            result.Cancellations.Should().BeGreaterThanOrEqualTo(1);
        }

        await using var read = fixture.CreateContext();
        var ids = new[] { old, recent, oldButCancelledLater };
        (await read.Dispatches.AsNoTracking().Where(d => ids.Contains(d.DispatchId)).Select(d => d.DispatchId).ToListAsync(TestContext.Current.CancellationToken))
            .Should().BeEquivalentTo([recent, oldButCancelledLater], "su última actividad es posterior al corte");
        (await read.Cancellations.AsNoTracking().Where(c => ids.Contains(c.DispatchId)).Select(c => c.DispatchId).ToListAsync(TestContext.Current.CancellationToken))
            .Should().BeEquivalentTo([oldButCancelledLater]);
    }
}
