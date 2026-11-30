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
    [Fact]
    public void Los_contratos_de_salida_van_al_topic_del_agregado_con_el_tipo_como_ce_type_y_la_orden_como_clave()
    {
        var registry = new IntegrationMessageRegistry().AddXmsContracts();

        registry.TryGet(OrderDeliveryContract.AcceptedType, out var accepted).Should().BeTrue();
        registry.TryGet(OrderDeliveryContract.RejectedType, out var rejected).Should().BeTrue();
        accepted.Topic.Should().Be("xms.entrega-orden-transporte.evento");
        rejected.Topic.Should().Be("xms.entrega-orden-transporte.evento");
        var message = new OrderDeliveryAccepted("ORD-77", 1, "TX-2026-ABCDEFGH")
        {
            AdapterCode = "ECO-TST-00", AdapterFamily = "ECO-TST", AdapterSystem = "ECO", OccurredAt = DateTimeOffset.UnixEpoch, OrtNumber = "O",
        };
        accepted.KeyFor(message).Should().Be("ORD-77");
    }

    [Fact]
    public void Solo_los_adaptadores_encendidos_tienen_suscripcion_con_grupo_derivado_del_codigo()
    {
        var runtime = new AdapterRuntime(new AdapterRegistry(AdapterCatalog.Registrations), [new FakeModule(TestHost.Eco)], new ServiceCollection().BuildServiceProvider());
        var settings = new AdapterSettingsCatalog(new XmsOptions { Adapters = { ["ECO-TST-00"] = new AdapterSettings { Enabled = true } } });

        var registry = XmsMessaging.Subscriptions(runtime, settings);

        registry.Subscriptions.Select(s => (s.Group, s.Topic, s.Contract)).Should().BeEquivalentTo(
        [
            ("xms-eco-tst-00", "sil.solicitud.evento", "sil.solicitud.orden-transporte-emitida"),
            ("xms-eco-tst-00", "sil.solicitud.evento", "sil.solicitud.orden-transporte-anulada"),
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
        provider.GetRequiredService<IKafkaRecordProcessor>().Should().BeOfType<AdapterGroupRecordProcessor>();
        provider.GetRequiredService<KafkaSubscriptionRegistry>().Subscriptions.Should().HaveCount(2);
        provider.GetRequiredService<IntegrationMessageRegistry>().Registrations.Should().HaveCount(2);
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
    public void El_resultado_va_al_outbox_con_clave_topic_y_cabeceras_de_adaptador()
    {
        using var provider = TestHost.Services(TestHost.Config(withDatabase: true, ecoEnabled: true)).BuildServiceProvider();
        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<XmsDbContext>();

        scope.ServiceProvider.GetRequiredService<IResultPublisher>().Stage(
            new OrderDeliveryRejected("ORD-5", 3, "TX-2026-ABCDEFGH")
            {
                AdapterCode = "ECO-TST-00", AdapterFamily = "ECO-TST", AdapterSystem = "ECO", OccurredAt = DateTimeOffset.UnixEpoch, ReasonCode = "x", Reason = "y", Origin = "provider", Errors = [new DeliveryError("x", null, "y")],
            });

        var row = context.ChangeTracker.Entries<OutboxMessageRecord>().Should().ContainSingle().Subject.Entity;
        row.Topic.Should().Be("xms.entrega-orden-transporte.evento");
        row.MessageKey.Should().Be("ORD-5");
        row.MessageType.Should().Be("xms.entrega-orden-transporte.rechazada");
        row.Payload.Should().Contain("\"adapterCode\":\"ECO-TST-00\"");
        row.Headers.Should().Contain("unimar.adapter.code").And.Contain("baggage").And.Contain("ce_source");
        row.Status.Should().Be("Pending");
    }

    [Fact]
    public void El_rechazo_se_serializa_con_origen_errores_y_los_campos_de_siempre()
    {
        using var provider = TestHost.Services(TestHost.Config(withDatabase: true, ecoEnabled: true)).BuildServiceProvider();
        using var scope = provider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<XmsDbContext>();

        scope.ServiceProvider.GetRequiredService<IResultPublisher>().Stage(
            new OrderDeliveryRejected("ORD-5", 3, "TX-2026-ABCDEFGH")
            {
                AdapterCode = "ECO-TST-00", AdapterFamily = "ECO-TST", AdapterSystem = "ECO", ErpCodigo = "ERP-1",
                OccurredAt = DateTimeOffset.UnixEpoch, ReasonCode = "a.1", Reason = "Uno; Dos", Origin = "xms-validation",
                Errors = [new DeliveryError("a.1", "campoUno", "Uno"), new DeliveryError("a.2", null, "Dos")],
            });

        var row = context.ChangeTracker.Entries<OutboxMessageRecord>().Should().ContainSingle().Subject.Entity;
        using var document = System.Text.Json.JsonDocument.Parse(row.Payload);
        var body = document.RootElement;
        body.GetProperty("reasonCode").GetString().Should().Be("a.1", "compatibilidad hacia atrás");
        body.GetProperty("reason").GetString().Should().Be("Uno; Dos", "compatibilidad hacia atrás");
        body.GetProperty("orderId").GetString().Should().Be("ORD-5");
        body.GetProperty("version").GetInt64().Should().Be(3);
        body.GetProperty("transactionId").GetString().Should().Be("TX-2026-ABCDEFGH");
        body.GetProperty("erpCodigo").GetString().Should().Be("ERP-1");
        body.TryGetProperty("occurredAt", out _).Should().BeTrue();
        body.GetProperty("origin").GetString().Should().Be("xms-validation");
        var errors = body.GetProperty("errors").EnumerateArray().ToList();
        errors.Should().HaveCount(2);
        errors[0].GetProperty("code").GetString().Should().Be("a.1");
        errors[0].GetProperty("field").GetString().Should().Be("campoUno");
        errors[0].GetProperty("message").GetString().Should().Be("Uno");
        errors[1].TryGetProperty("field", out _).Should().BeFalse("un campo ausente se omite");
    }
}
