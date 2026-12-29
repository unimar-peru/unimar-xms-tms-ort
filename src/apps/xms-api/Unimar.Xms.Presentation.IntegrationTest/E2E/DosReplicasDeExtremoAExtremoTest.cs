using Confluent.Kafka;
using Confluent.Kafka.Admin;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Unimar.Xms.Infrastructure.Messaging;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Presentation.IntegrationTest.E2E;

/// <summary>Un entorno propio (Kafka y SQL Server reales) para poder tirar la réplica líder sin afectar a las demás pruebas de eco.</summary>
public sealed class DosReplicasBrokerEnvironment : BrokerEnvironment
{
    /// <summary>La primera réplica es el host del entorno; la segunda la arma la prueba.</summary>
    protected override XmsHostFactory CreateHost() => new EcoHostFactory(BootstrapServers, ConnectionString);
}

[CollectionDefinition(Name)]
public sealed class DosReplicasBrokerCollection : ICollectionFixture<DosReplicasBrokerEnvironment>
{
    public const string Name = "DosReplicasBroker";
}

/// <summary>
/// Dos réplicas del host de XMS contra el MISMO Kafka y la MISMA base (D-036): solo una consume (UN miembro en el grupo del adaptador);
/// si la líder pierde el candado, deja de consumir y la que esperaba asume; el flujo de órdenes sigue sin duplicar acuses.
/// </summary>
[Collection(DosReplicasBrokerCollection.Name)]
public sealed class DosReplicasDeExtremoAExtremoTest(DosReplicasBrokerEnvironment broker)
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;
    private static readonly AdapterCode Eco = AdapterCode.Parse("ECO-TST-00");
    private const string Group = "xms-eco-tst-00";

    private void Require() => Assert.SkipUnless(broker.IsAvailable, broker.UnavailableReason);

    private static bool IsLeader(XmsHostFactory host) => host.Services.GetServices<IHostedService>().OfType<LeaderGatedConsumers>().Single().IsHeld(Eco);

    // Lo que tarda como mucho la líder en notar que perdió el candado: su latido y el plazo de comprobarlo, un segundo cada uno en EcoHostFactory, con
    // margen para una máquina cargada.
    private static readonly TimeSpan LossNoticed = TimeSpan.FromSeconds(10);

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what, TimeSpan? limit = null)
    {
        var deadline = DateTime.UtcNow + (limit ?? TimeSpan.FromSeconds(60));
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(250, Cancel);
        }

        throw new TimeoutException($"No se cumplió a tiempo: {what}.");
    }

    private async Task<int> MembersAsync()
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = broker.BootstrapServers }).Build();
        var result = await admin.DescribeConsumerGroupsAsync([Group]);
        return result.ConsumerGroupDescriptions.Single().Members.Count;
    }

    private async Task KillLeaderSessionAsync()
    {
        await using var admin = new SqlConnection(broker.ConnectionString);
        await admin.OpenAsync(Cancel);
        await using var find = admin.CreateCommand();
        find.CommandText = "SELECT request_session_id FROM sys.dm_tran_locks WHERE resource_type = 'APPLICATION' AND resource_description LIKE '%xms:leader:ECO-TST-00%'";
        var spid = Convert.ToInt32(await find.ExecuteScalarAsync(Cancel), System.Globalization.CultureInfo.InvariantCulture);
        await using var kill = admin.CreateCommand();
        kill.CommandText = $"KILL {spid}";
        await kill.ExecuteNonQueryAsync(Cancel);
    }

    [Fact]
    public async Task Solo_la_lider_consume_y_al_perder_el_candado_la_que_espera_asume_sin_duplicar_acuses()
    {
        Require();
        var first = broker.Host!;
        await WaitUntilAsync(() => Task.FromResult(IsLeader(first)), "la primera réplica toma el candado");
        await using var second = new EcoHostFactory(broker.BootstrapServers, broker.ConnectionString);
        _ = second.Server;
        await Task.Delay(TimeSpan.FromSeconds(5), Cancel);

        IsLeader(first).Should().BeTrue();
        IsLeader(second).Should().BeFalse("la segunda espera SIN consumir");
        var order1 = Seeds.NewOrderId();
        await broker.PublishAsync(Seeds.Issued(order1, 1));
        (await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order1, 1)).Should().HaveCount(1);
        (await MembersAsync()).Should().Be(1, "un solo consumidor en el grupo del adaptador aunque haya dos réplicas");

        await KillLeaderSessionAsync();

        await WaitUntilAsync(() => Task.FromResult(IsLeader(second)), "la segunda réplica asume");
        // La segunda puede tomar el candado antes del latido con que la primera nota que lo perdió; hasta entonces, el relevo la tiene sin consumir.
        await WaitUntilAsync(() => Task.FromResult(!IsLeader(first)), "la primera nota la pérdida y deja de consumir", LossNoticed);
        IsLeader(second).Should().BeTrue("la segunda sigue siendo la líder: la primera no recuperó el candado");
        var order2 = Seeds.NewOrderId();
        await broker.PublishAsync(Seeds.Issued(order2, 1));
        (await broker.ReadAsync(TmsOrderAcknowledgementContract.Topic, order2, 1)).Should().HaveCount(1, "la nueva líder consume la orden");
        (await MembersAsync()).Should().Be(1, "la anterior cerró su consumidor antes de que la nueva arrancara el suyo");
        broker.ReadUntilEnd(TmsOrderAcknowledgementContract.Topic, order1).Should().HaveCount(1);
        broker.ReadUntilEnd(TmsOrderAcknowledgementContract.Topic, order2).Should().HaveCount(1);
    }
}
