using System.Text;
using Confluent.Kafka;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Messaging;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Infrastructure.Messaging;

namespace Unimar.Xms.Infrastructure.Test.Messaging;

public sealed class AdapterGroupRecordProcessorTest
{
    private sealed class Inner(IConsumptionScope scope) : IKafkaRecordProcessor
    {
        public int Calls { get; private set; }

        public AdapterCode? SeenAdapter { get; private set; }

        public TransactionId? SeenTransaction { get; private set; }

        public Task<bool> ProcessAsync(string group, ConsumeResult<string, byte[]> record, int attempt, CancellationToken cancellationToken)
        {
            Calls++;
            SeenAdapter = scope.Adapter;
            SeenTransaction = scope.Transaction;
            return Task.FromResult(false);
        }
    }

    private static ConsumeResult<string, byte[]> Record(string? type, string? baggage = null)
    {
        var headers = new Headers();
        if (type is not null)
        {
            headers.Add("ce_type", Encoding.UTF8.GetBytes(type));
        }

        if (baggage is not null)
        {
            headers.Add("baggage", Encoding.UTF8.GetBytes(baggage));
        }

        return new ConsumeResult<string, byte[]> { Message = new Message<string, byte[]> { Key = "ORD-1", Value = [], Headers = headers } };
    }

    private static (AdapterGroupRecordProcessor Processor, Inner Inner) Build()
    {
        var scope = new ConsumptionScope();
        var subscriptions = new KafkaSubscriptionRegistry()
            .AddOrderedConsumer<Application.Orders.SilOrderIssued>("xms-eco-tst-00", "sil.solicitud.evento", "sil.solicitud.orden-transporte-emitida");
        var inner = new Inner(scope);
        var guard = new ConsumptionGuard(subscriptions, NullLogger<ConsumptionGuard>.Instance);
        return (new AdapterGroupRecordProcessor(inner, guard, scope), inner);
    }

    [Fact]
    public async Task Fija_el_adaptador_del_grupo_y_el_localizador_adoptado_para_el_manejador()
    {
        var (processor, inner) = Build();

        await processor.ProcessAsync("xms-eco-tst-00", Record("sil.solicitud.orden-transporte-emitida", "unimar.transaction.id=TX-2026-ABCDEFGH"), 1, CancellationToken.None);

        inner.Calls.Should().Be(1);
        inner.SeenAdapter!.ToString().Should().Be("ECO-TST-00");
        inner.SeenTransaction!.Value.Should().Be("TX-2026-ABCDEFGH");
    }

    [Fact]
    public async Task Sin_localizador_valido_el_ambito_no_lleva_ninguno_y_el_manejador_acuna_uno()
    {
        var (processor, inner) = Build();

        await processor.ProcessAsync("xms-eco-tst-00", Record("sil.solicitud.orden-transporte-emitida"), 1, CancellationToken.None);

        inner.SeenTransaction.Should().BeNull();
    }

    [Fact]
    public async Task Un_contrato_ajeno_se_ignora_y_se_confirma_sin_llegar_al_manejador()
    {
        var (processor, inner) = Build();

        var duplicate = await processor.ProcessAsync("xms-eco-tst-00", Record("sil.solicitud.otra-cosa"), 1, CancellationToken.None);

        duplicate.Should().BeFalse();
        inner.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Sin_ce_type_el_bloque_decide_y_lo_trata_como_permanente()
    {
        var (processor, inner) = Build();

        await processor.ProcessAsync("xms-eco-tst-00", Record(null), 1, CancellationToken.None);

        inner.Calls.Should().Be(1);
    }

    [Fact]
    public async Task Un_grupo_que_no_deriva_de_un_adaptador_es_permanente()
    {
        var (processor, inner) = Build();

        var run = () => processor.ProcessAsync("sil-resultado-entrega-orden", Record("x"), 1, CancellationToken.None);

        await run.Should().ThrowAsync<KafkaPermanentMessageException>();
        inner.Calls.Should().Be(0);
    }
}
