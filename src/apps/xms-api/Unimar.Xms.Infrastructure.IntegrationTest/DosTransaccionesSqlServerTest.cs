using System.Collections.Concurrent;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Shells.Net.Messaging;
using Unimar.Xms.Application;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;
using Unimar.Xms.Infrastructure.IntegrationTest.Support;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure.IntegrationTest;

/// <summary>
/// D-027 contra SQL Server real, con las piezas reales de XMS (casos de uso, transacciones cortas, inbox, outbox) y un «tercero»
/// que, como LOGAWARE, hace upsert por <c>erpCodigo</c>: la llamada corre SIN transacción ni conexión de base abierta, y una caída
/// entre la reserva y el registro, una entrega duplicada o una versión que adelanta a otra no duplican ni el tercero ni el resultado.
/// </summary>
[Collection(SqlServerCollection.Name)]
public sealed class DosTransaccionesSqlServerTest(SqlServerFixture fixture)
{
    private void RequireSqlServer() => Assert.SkipUnless(fixture.IsAvailable, fixture.UnavailableReason);

    /// <summary>Un «proceso» de XMS: el grafo real de servicios sobre la base de la prueba, con su tercero.</summary>
    private ServiceProvider NewProcess(FakeThirdParty thirdParty) => XmsTestProcess.Build(fixture.ConnectionString, thirdParty);

    private static OrderRequest Request(string order, string erp, long version) => XmsTestProcess.Request(order, erp, version);

    private static async Task DeliverAsync(ServiceProvider process, OrderRequest request, CancellationToken cancellationToken)
    {
        await using var scope = process.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OrderProcessor>().ProcessAsync(request, cancellationToken);
    }

    private async Task<OrderCorrelation> CorrelationAsync(string order)
    {
        await using var db = fixture.CreateContext();
        var id = OrderId.Create(order).Value;
        return await db.Correlations.AsNoTracking().SingleAsync(c => c.OrderId == id, TestContext.Current.CancellationToken);
    }

    private async Task<(int Outbox, int Inbox)> RowsAsync(string order, Guid? message = null)
    {
        await using var db = fixture.CreateContext();
        var trace = $"\"serviceOrderCode\":\"{order}\"";
        var outbox = await db.Set<OutboxMessageRecord>().CountAsync(r => r.Payload.Contains(trace), TestContext.Current.CancellationToken);
        var inbox = message is { } id ? await db.Set<InboxMessageRecord>().CountAsync(r => r.MessageId == id, TestContext.Current.CancellationToken) : 0;
        return (outbox, inbox);
    }

    private static string NewOrder() => $"ORD-{Guid.NewGuid():N}";

    private static string NewErp() => $"ERP-{Guid.NewGuid():N}"[..20];

    [Fact]
    public async Task Durante_la_llamada_al_tercero_no_hay_transaccion_ni_conexion_abierta_y_la_orden_ya_esta_reservada_en_curso()
    {
        RequireSqlServer();
        var thirdParty = new FakeThirdParty();
        using var process = NewProcess(thirdParty);
        var order = NewOrder();
        var erp = NewErp();
        bool? transactionOpen = null;
        string? connectionState = null;
        CorrelationStatus? statusSeenByThirdParty = null;
        int? openInServer = null;
        await using var scope = process.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<XmsDbContext>();
        thirdParty.OnCall = async _ =>
        {
            transactionOpen = db.Database.CurrentTransaction is not null;
            connectionState = db.Database.GetDbConnection().State.ToString();
            await using var probe = fixture.CreateContext();
            statusSeenByThirdParty = (await probe.Correlations.AsNoTracking().SingleAsync(c => c.OrderId == OrderId.Create(order).Value)).Status;
            openInServer = await probe.Database.SqlQuery<int>($"""
                SELECT COUNT(*) AS [Value]
                FROM sys.dm_tran_session_transactions t
                JOIN sys.dm_exec_sessions s ON s.session_id = t.session_id
                WHERE s.is_user_process = 1 AND s.session_id <> @@SPID AND s.database_id = DB_ID() AND s.program_name <> 'xms-outbox-relay'
                """).SingleAsync();
        };

        await scope.ServiceProvider.GetRequiredService<OrderProcessor>().ProcessAsync(Request(order, erp, 1), TestContext.Current.CancellationToken);

        transactionOpen.Should().BeFalse("el contexto no tiene transacción durante la llamada");
        connectionState.Should().Be("Closed", "la conexión volvió al pool antes de llamar");
        openInServer.Should().Be(0, "SQL Server no ve ninguna transacción abierta");
        statusSeenByThirdParty.Should().Be(CorrelationStatus.Received, "la reserva ya estaba confirmada «en curso»");
        (await CorrelationAsync(order)).Status.Should().Be(CorrelationStatus.Accepted);
    }

    [Fact]
    public async Task Si_el_proceso_cae_tras_llamar_y_antes_de_registrar_la_orden_queda_en_curso_y_la_reentrega_la_retoma_sin_duplicar_nada()
    {
        RequireSqlServer();
        var thirdParty = new FakeThirdParty();
        var order = NewOrder();
        var erp = NewErp();
        var message = Guid.NewGuid();
        thirdParty.OnCall = _ => throw new OperationCanceledException("el proceso cae después de que el tercero recibió la orden");
        using (var crashing = NewProcess(thirdParty))
        {
            var crash = () => DeliverAsync(crashing, (Request(order, erp, 1) with { MessageId = message }), TestContext.Current.CancellationToken);
            await crash.Should().ThrowAsync<OperationCanceledException>();
        }

        (await CorrelationAsync(order)).Status.Should().Be(CorrelationStatus.Received, "huérfana: reservada y sin resultado");
        (await RowsAsync(order, message)).Should().Be((0, 0), "ni resultado ni marca en el inbox: la reentrega se procesa");
        thirdParty.OnCall = null;

        using var restarted = NewProcess(thirdParty);
        await DeliverAsync(restarted, (Request(order, erp, 1) with { MessageId = message }), TestContext.Current.CancellationToken);

        (await CorrelationAsync(order)).Status.Should().Be(CorrelationStatus.Accepted);
        (await CorrelationAsync(order)).OrtNumber.Should().Be("ORT-" + erp);
        (await RowsAsync(order, message)).Should().Be((1, 1), "un solo resultado y el mensaje marcado");
        thirdParty.Orders.Should().Be(1, "el upsert por erpCodigo no duplica la orden en el tercero");
        thirdParty.Calls.Should().Be(2, "la llamada se repitió");
    }

    [Fact]
    public async Task La_reentrega_del_mismo_mensaje_ya_resuelto_no_llama_ni_publica_otra_vez()
    {
        RequireSqlServer();
        var thirdParty = new FakeThirdParty();
        using var process = NewProcess(thirdParty);
        var order = NewOrder();
        var erp = NewErp();
        var message = Guid.NewGuid();
        await DeliverAsync(process, (Request(order, erp, 1) with { MessageId = message }), TestContext.Current.CancellationToken);

        await DeliverAsync(process, (Request(order, erp, 1) with { MessageId = message }), TestContext.Current.CancellationToken);

        thirdParty.Calls.Should().Be(1);
        (await RowsAsync(order, message)).Should().Be((1, 1));
    }

    [Fact]
    public async Task Dos_entregas_solapadas_del_mismo_mensaje_publican_un_solo_resultado()
    {
        RequireSqlServer();
        var thirdParty = new FakeThirdParty();
        using var process = NewProcess(thirdParty);
        var order = NewOrder();
        var erp = NewErp();
        var message = Guid.NewGuid();
        var firstInCall = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        thirdParty.OnCall = async _ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                firstInCall.SetResult();
                await releaseFirst.Task;
            }
        };
        var first = DeliverAsync(process, (Request(order, erp, 1) with { MessageId = message }), TestContext.Current.CancellationToken);
        await firstInCall.Task;

        await DeliverAsync(process, (Request(order, erp, 1) with { MessageId = message }), TestContext.Current.CancellationToken);
        releaseFirst.SetResult();
        await first;

        (await RowsAsync(order, message)).Should().Be((1, 1), "la primera en cerrar gana; la otra ve el mensaje ya marcado");
        thirdParty.Orders.Should().Be(1);
        (await CorrelationAsync(order)).Status.Should().Be(CorrelationStatus.Accepted);
    }

    [Fact]
    public async Task Una_version_posterior_que_se_resuelve_mientras_la_anterior_espera_al_tercero_no_es_pisada_por_el_resultado_viejo()
    {
        RequireSqlServer();
        var thirdParty = new FakeThirdParty();
        using var process = NewProcess(thirdParty);
        var order = NewOrder();
        var erp = NewErp();
        var firstInCall = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        thirdParty.OnCall = async _ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                firstInCall.SetResult();
                await releaseFirst.Task;
            }
        };
        var v1 = DeliverAsync(process, Request(order, erp, 1), TestContext.Current.CancellationToken);
        await firstInCall.Task;
        await DeliverAsync(process, Request(order, erp, 2), TestContext.Current.CancellationToken);

        releaseFirst.SetResult();
        await v1;

        var row = await CorrelationAsync(order);
        row.LastVersion.Value.Should().Be(2);
        row.Status.Should().Be(CorrelationStatus.Accepted);
        (await RowsAsync(order)).Outbox.Should().Be(1, "solo el resultado de la versión vigente");
    }

    [Fact]
    public async Task Una_version_menor_o_igual_a_la_resuelta_se_descarta_en_una_transaccion_corta_sin_llamar()
    {
        RequireSqlServer();
        var thirdParty = new FakeThirdParty();
        using var process = NewProcess(thirdParty);
        var order = NewOrder();
        var erp = NewErp();
        await DeliverAsync(process, Request(order, erp, 2), TestContext.Current.CancellationToken);

        await DeliverAsync(process, Request(order, erp, 1), TestContext.Current.CancellationToken);
        await DeliverAsync(process, Request(order, erp, 2), TestContext.Current.CancellationToken);

        thirdParty.Calls.Should().Be(1);
        (await RowsAsync(order)).Outbox.Should().Be(1);
        (await CorrelationAsync(order)).LastVersion.Value.Should().Be(2);
    }
}
