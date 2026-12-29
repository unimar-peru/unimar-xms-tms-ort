using System.Text;
using Confluent.Kafka;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Xms.Application.Messaging;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;
using Unimar.Xms.Infrastructure.Messaging;

namespace Unimar.Xms.Infrastructure.Test.Messaging;

public sealed class AdapterGroupRecordProcessorTest
{
    /// <summary>Logger del guardián que recuerda el ámbito abierto, para ver qué lleva el log mientras corre el manejador.</summary>
    private sealed class ScopeLogger : ILogger<ConsumptionGuard>
    {
        public IReadOnlyDictionary<string, object>? Current { get; private set; }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            var previous = Current;
            Current = state as IReadOnlyDictionary<string, object>;
            return new Release(this, previous);
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
        }

        private sealed class Release(ScopeLogger owner, IReadOnlyDictionary<string, object>? previous) : IDisposable
        {
            public void Dispose() => owner.Current = previous;
        }
    }

    private sealed class FixedTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 18, 21, 0, 0, TimeSpan.Zero);
    }

    private sealed class Inner(IConsumptionScope scope, ScopeLogger logger) : IKafkaRecordProcessor
    {
        public int Calls { get; private set; }

        public IReadOnlyDictionary<string, object>? SeenLogScope { get; private set; }

        public AdapterCode? SeenAdapter { get; private set; }

        public TransactionId? SeenTransaction { get; private set; }

        public Task<bool> ProcessAsync(string group, ConsumeResult<string, byte[]> record, int attempt, CancellationToken cancellationToken)
        {
            Calls++;
            SeenAdapter = scope.Adapter;
            SeenTransaction = scope.Transaction;
            SeenLogScope = logger.Current;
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
            .AddOrderedConsumer<Application.Orders.ServiceOrderSent>("xms-eco-tst-00", "sil.job.event", "sil.job.service-order-sent");
        var logger = new ScopeLogger();
        var inner = new Inner(scope, logger);
        var guard = new ConsumptionGuard(subscriptions, new FixedTime(), logger);
        return (new AdapterGroupRecordProcessor(inner, guard, scope), inner);
    }

    [Fact]
    public async Task Fija_el_adaptador_del_grupo_y_el_localizador_adoptado_para_el_manejador()
    {
        var (processor, inner) = Build();

        await processor.ProcessAsync("xms-eco-tst-00", Record("sil.job.service-order-sent", "unimar.transaction.id=TX-2026-ABCDEFGH"), 1, CancellationToken.None);

        inner.Calls.Should().Be(1);
        inner.SeenAdapter!.ToString().Should().Be("ECO-TST-00");
        inner.SeenTransaction!.Value.Should().Be("TX-2026-ABCDEFGH");
    }

    [Fact]
    public async Task Sin_localizador_se_acuna_uno_y_el_ambito_de_log_lo_lleva_como_transactionId()
    {
        var (processor, inner) = Build();

        await processor.ProcessAsync("xms-eco-tst-00", Record("sil.job.service-order-sent"), 1, CancellationToken.None);

        // ADR-0096 §2.1: todo log del consumo lleva transactionId; el acuñado es el MISMO que verá el manejador (no acuña otro).
        inner.SeenTransaction.Should().NotBeNull();
        inner.SeenTransaction!.Value.Should().MatchRegex("^TX-2026-[0-9A-Z]{8}$");
        inner.SeenLogScope.Should().NotBeNull();
        inner.SeenLogScope![AdapterAttributes.LogTransactionId].Should().Be(inner.SeenTransaction.Value);
        inner.SeenLogScope[AdapterAttributes.Code].Should().Be("ECO-TST-00");
    }

    [Fact]
    public async Task Con_localizador_recibido_el_ambito_de_log_y_el_manejador_usan_ese()
    {
        var (processor, inner) = Build();

        await processor.ProcessAsync("xms-eco-tst-00", Record("sil.job.service-order-sent", "unimar.transaction.id=TX-2026-ABCDEFGH"), 1, CancellationToken.None);

        inner.SeenTransaction!.Value.Should().Be("TX-2026-ABCDEFGH");
        inner.SeenLogScope![AdapterAttributes.LogTransactionId].Should().Be("TX-2026-ABCDEFGH");
    }

    [Fact]
    public void La_clave_del_localizador_en_el_log_es_transactionId_como_en_la_peticion_HTTP() =>
        AdapterAttributes.LogTransactionId.Should().Be("transactionId");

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
