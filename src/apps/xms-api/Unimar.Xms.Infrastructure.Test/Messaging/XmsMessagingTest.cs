using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Shells.Net.Messaging;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Shells.Net.Messaging.Outbox.EfCore.SqlServer;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Infrastructure.Messaging;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure.Test.Messaging;

public sealed class XmsMessagingTest
{
    [Theory]
    [InlineData("xms.tms-order.accepted")]
    [InlineData("xms.tms-order.rejected")]
    [InlineData("xms.tms-order.failed")]
    [InlineData("xms.tms-order.cancelled")]
    public void El_acuse_va_a_xms_tms_order_event_con_su_ce_type_y_el_dispatchId_como_clave(string type)
    {
        var registry = new IntegrationMessageRegistry().AddXmsContracts();

        registry.TryGet(type, out var contract).Should().BeTrue();
        contract.Topic.Should().Be("xms.tms-order.event");
        contract.KeyFor(AckOf(type)).Should().Be("0193b5a0-1c2d-7e3f-8a4b-5c6d7e8f9a02");
        registry.Registrations.Should().HaveCount(4);
    }

    private static TmsOrderAcknowledgement AckOf(string type)
    {
        var (id, target) = (Guid.Parse("0193b5a0-1c2d-7e3f-8a4b-5c6d7e8f9a02"), new TmsOrderTarget("LOGAWARE_TMS", Guid.NewGuid()));
        return type switch
        {
            "xms.tms-order.accepted" => new TmsOrderAccepted { DispatchId = id, TargetSystem = target, OccurredAt = DateTimeOffset.UnixEpoch },
            "xms.tms-order.rejected" => new TmsOrderRejected { DispatchId = id, TargetSystem = target, OccurredAt = DateTimeOffset.UnixEpoch },
            "xms.tms-order.failed" => new TmsOrderFailed { DispatchId = id, TargetSystem = target, OccurredAt = DateTimeOffset.UnixEpoch },
            _ => new TmsOrderCancelled { DispatchId = id, TargetSystem = target, OccurredAt = DateTimeOffset.UnixEpoch },
        };
    }

    [Fact]
    public void Solo_los_adaptadores_encendidos_tienen_suscripcion_con_grupo_derivado_del_codigo()
    {
        var runtime = new AdapterRuntime(new AdapterRegistry(AdapterCatalog.Registrations), [new FakeModule(TestHost.Eco)], new ServiceCollection().BuildServiceProvider());
        var settings = new AdapterSettingsCatalog(new XmsOptions { Adapters = { ["ECO-TST-00"] = new AdapterSettings { Enabled = true } } });

        var registry = XmsMessaging.Subscriptions(runtime, settings);

        registry.Subscriptions.Select(s => (s.Group, s.Topic, s.Contract)).Should().BeEquivalentTo(
        [
            ("xms-eco-tst-00", "sil.job.event", "sil.job.service-order-sent"),
        ]);
        KafkaNaming.IsGroup("xms-eco-tst-00").Should().BeTrue();
        KafkaNaming.DeadLetterTopic("xms-eco-tst-00").Should().Be("dlq.xms-eco-tst-00");
    }

    [Fact]
    public void Un_adaptador_apagado_no_consume()
    {
        var runtime = new AdapterRuntime(new AdapterRegistry(AdapterCatalog.Registrations), [new FakeModule(TestHost.Eco)], new ServiceCollection().BuildServiceProvider());

        XmsMessaging.Subscriptions(runtime, new AdapterSettingsCatalog(new XmsOptions())).Subscriptions.Should().BeEmpty();
    }

    [Fact]
    public void Encender_un_codigo_sin_modulo_hace_fallar_las_suscripciones()
    {
        var runtime = new AdapterRuntime(new AdapterRegistry(AdapterCatalog.Registrations), [], new ServiceCollection().BuildServiceProvider());
        var settings = new AdapterSettingsCatalog(new XmsOptions { Adapters = { ["LGW-ORT-06"] = new AdapterSettings { Enabled = true } } });

        FluentActions.Invoking(() => XmsMessaging.Subscriptions(runtime, settings)).Should().Throw<InvalidOperationException>().WithMessage("*LGW-ORT-06*");
    }

    [Fact]
    public void El_host_arma_el_bloque_de_mensajeria_con_las_piezas_de_XMS()
    {
        using var provider = TestHost.Services(TestHost.Config(withDatabase: true, ecoEnabled: true)).BuildServiceProvider();
        using var scope = provider.CreateScope();

        provider.GetRequiredService<IMessageFailureClassifier>().Should().BeOfType<XmsFailureClassifier>();
        provider.GetRequiredService<IKafkaRecordProcessor>().Should().BeOfType<FailureAcknowledgingProcessor>();
        // El grupo del adaptador encendido y, desde D-011, el de la proyección de lugares de MDM.
        provider.GetRequiredService<KafkaSubscriptionRegistry>().Subscriptions.Select(sub => sub.Group)
            .Should().HaveCount(2).And.Contain(Unimar.Xms.Application.Homologation.MdmPartyStateContract.ConsumerGroup);
        provider.GetRequiredService<IntegrationMessageRegistry>().Registrations.Should().HaveCount(4);
        scope.ServiceProvider.GetRequiredService<IResultPublisher>().Should().BeOfType<OutboxResultPublisher>();
        scope.ServiceProvider.GetRequiredService<OutboxWriter>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<XmsDbContext>().Should().NotBeNull();
    }

    [Fact]
    public async Task El_inbox_y_la_transaccion_son_los_de_XMS_y_no_envuelven_el_manejador_en_una_transaccion_larga_D_027()
    {
        using var provider = TestHost.Services(TestHost.Config(withDatabase: true, ecoEnabled: true)).BuildServiceProvider();
        using var scope = provider.CreateScope();
        var inbox = scope.ServiceProvider.GetRequiredService<IInboxStore>();
        var ran = 0;

        // Si fuera el del bloque, abriría una transacción contra la base ficticia y fallaría: el de XMS solo entrega el manejador.
        var applied = await inbox.TryExecuteOnceAsync("xms-eco-tst-00", Guid.NewGuid(), _ =>
        {
            ran++;
            return Task.CompletedTask;
        }, CancellationToken.None);

        inbox.Should().BeOfType<XmsInboxStore>();
        applied.Should().BeTrue();
        ran.Should().Be(1);
        scope.ServiceProvider.GetRequiredService<IShortTransaction>().Should().BeSameAs(scope.ServiceProvider.GetRequiredService<EfShortTransaction>());
    }

    [Fact]
    public void El_acuse_va_al_outbox_con_clave_topic_cabeceras_de_adaptador_y_el_cuerpo_de_ADR_0304_sin_omitir_nulos()
    {
        using var provider = TestHost.Services(TestHost.Config(withDatabase: true, ecoEnabled: true)).BuildServiceProvider();
        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<XmsDbContext>();

        scope.ServiceProvider.GetRequiredService<IResultPublisher>().Stage(new TmsOrderRejected
            {
                DispatchId = Guid.Parse("0193b5a0-1c2d-7e3f-8a4b-5c6d7e8f9a02"), TargetSystem = new TmsOrderTarget("LOGAWARE_TMS", Guid.Parse("0193b500-7c2e-7a10-8b3c-4d5e6f708501")),
                ServiceOrderCode = "OS-00012-01-02", ReasonCode = "a.1", Reason = "a.1: Uno; a.2: Dos", OccurredAt = DateTimeOffset.UnixEpoch,
            }, new AcknowledgementTrace(Domain.Adapters.AdapterCode.Parse("ECO-TST-00"), Domain.Common.TransactionId.Create("TX-2026-ABCDEFGH").Value));

        var row = context.ChangeTracker.Entries<OutboxMessageRecord>().Should().ContainSingle().Subject.Entity;
        row.Topic.Should().Be("xms.tms-order.event");
        row.MessageKey.Should().Be("0193b5a0-1c2d-7e3f-8a4b-5c6d7e8f9a02");
        row.MessageType.Should().Be("xms.tms-order.rejected");
        row.Headers.Should().Contain("unimar.adapter.code").And.Contain("baggage").And.Contain("ce_source");
        row.Status.Should().Be("Pending");
        using var document = System.Text.Json.JsonDocument.Parse(row.Payload);
        var body = document.RootElement;
        body.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            "schemaVersion", "dispatchId", "result", "targetSystem", "serviceOrderCode", "externalReference", "reasonCode", "reason", "occurredAt");
        body.GetProperty("result").GetString().Should().Be("REJECTED");
        body.GetProperty("externalReference").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null, "los nulos viajan: SIL lee el cuerpo completo");
        body.GetProperty("targetSystem").GetProperty("code").GetString().Should().Be("LOGAWARE_TMS");
        body.TryGetProperty("adapterCode", out _).Should().BeFalse("el adaptador va en las cabeceras, no en el cuerpo del contrato");
    }
}
