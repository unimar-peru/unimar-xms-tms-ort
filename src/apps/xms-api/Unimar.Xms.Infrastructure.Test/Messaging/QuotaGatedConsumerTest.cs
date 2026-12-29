using System.Reflection;
using System.Text;
using Confluent.Kafka;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Unimar.Xms.Application.Orders;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Infrastructure.Messaging;

namespace Unimar.Xms.Infrastructure.Test.Messaging;

/// <summary>
/// La espera de cupo antes de entregar una orden al anfitrión de consumo: sigue sondeando con todo en pausa, no pierde ni adelanta registros y sale
/// al momento cuando el consumidor se para.
/// </summary>
public sealed class QuotaGatedConsumerTest : IDisposable
{
    private static readonly TopicPartition P0 = new("sil.job.event", 0);
    private static readonly TopicPartition P1 = new("sil.job.event", 1);
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(1);

    private readonly Clock _time = new();
    private readonly FakeBroker _broker;
    private readonly CallQuota _quota;
    private readonly CancellationTokenSource _stopping = new();
    private readonly IConsumer<string, byte[]> _consumer;

    public QuotaGatedConsumerTest()
    {
        _broker = new FakeBroker(_time);
        _quota = new CallQuota(new CallQuotaOptions { Limit = 5, Window = TimeSpan.FromHours(1), PauseWithoutRetryAfter = TimeSpan.FromMinutes(10) }, new CallProfile(5, TimeSpan.Zero), _time);
        _consumer = QuotaGatedConsumer.Around(FakeConsumer.Of(_broker), new QuotaWatch(AdapterCode.Parse("LGW-ORT-06"), _quota, _stopping.Token), NullLogger.Instance);
    }

    public void Dispose() => _stopping.Dispose();

    [Fact]
    public void Con_cupo_la_orden_se_entrega_al_momento()
    {
        _broker.Publish(P0, 0);

        _consumer.Consume(Step)!.Offset.Value.Should().Be(0);
        _broker.Paused.Should().BeEmpty();
        _time.Elapsed.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void Sin_cupo_la_orden_se_retiene_sondeando_con_todo_en_pausa_y_se_entrega_ella_misma_al_haberlo()
    {
        _quota.Take();
        _broker.Publish(P0, 0);
        _broker.Publish(P0, 1);
        _broker.Publish(P1, 0);

        var record = _consumer.Consume(Step)!;

        record.TopicPartitionOffset.Should().Be(new TopicPartitionOffset(P0, 0));
        _time.Elapsed.Should().Be(TimeSpan.FromHours(1), "esperó a que venciera la llamada contada");
        _broker.LongestSilence.Should().BeLessThanOrEqualTo(Step, "nunca dejó de sondear: el bróker no lo expulsa");
        _broker.PausedWhileWaiting.Should().BeEquivalentTo([P0, P1]);
        _broker.Paused.Should().BeEmpty("lo que pausó lo reanuda");
        _consumer.Consume(Step)!.TopicPartitionOffset.Should().Be(new TopicPartitionOffset(P0, 1), "sigue el orden");
        _consumer.Consume(Step)!.TopicPartitionOffset.Should().Be(new TopicPartitionOffset(P1, 0));
    }

    [Fact]
    public void Un_evento_que_no_es_una_orden_no_espera_cupo()
    {
        _quota.Take();
        _broker.Publish(P0, 0, type: "sil.job.updated");

        _consumer.Consume(Step)!.Offset.Value.Should().Be(0);
        _time.Elapsed.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void Un_reintento_pendiente_del_anfitrion_espera_cupo_y_su_particion_sigue_en_pausa()
    {
        _broker.Publish(P0, 0);
        _broker.Publish(P1, 0);
        _consumer.Consume(Step);
        _consumer.Pause([P0]);
        _quota.Take();

        _consumer.Consume(Step).Should().BeNull("el anfitrión reintenta en su vuelta siguiente, ya con cupo");

        _time.Elapsed.Should().Be(TimeSpan.FromHours(1));
        _broker.Paused.Should().Equal([P0], "la pausa del anfitrión no es de la espera");
    }

    [Fact]
    public void Resuelto_el_reintento_el_consumo_sigue_sin_esperar()
    {
        _consumer.Pause([P0]);
        _consumer.Resume([P0]);
        _quota.Take();

        _consumer.Consume(Step).Should().BeNull("no hay nada que leer");

        _time.Elapsed.Should().Be(Step);
    }

    [Fact]
    public void Al_parar_durante_la_espera_sale_enseguida_y_no_entrega_nada_mas()
    {
        _quota.Take();
        _broker.Publish(P0, 0);
        _broker.Publish(P0, 1);
        _broker.OnPoll = () =>
        {
            if (_time.Elapsed > TimeSpan.FromMinutes(5))
            {
                _stopping.Cancel();
            }
        };

        _consumer.Consume(Step).Should().BeNull();
        _time.Elapsed.Should().BeLessThan(TimeSpan.FromMinutes(6));
        _time.Advance(TimeSpan.FromHours(2));
        _consumer.Consume(Step).Should().BeNull("entregar el registro 1 confirmaría un offset posterior a la orden retenida y se perdería");
    }

    [Fact]
    public void Si_la_particion_se_cede_durante_la_espera_la_orden_no_se_entrega_aqui()
    {
        _quota.Take();
        _broker.Publish(P0, 0);
        _broker.OnPoll = () => _broker.Assignment.Remove(P0);

        _consumer.Consume(Step).Should().BeNull("la reentrega a su nuevo dueño el bróker");
    }

    [Theory]
    [InlineData(3)]      // El bróker reentrega la orden durante la espera: la partición vuelve sin pausa.
    [InlineData(3600)]   // Vuelve al acabar el último sondeo: no llega a reentregarla antes de que haya cupo.
    public void Si_la_particion_se_quita_y_vuelve_a_este_consumidor_durante_la_espera_cada_orden_se_entrega_una_vez_y_en_orden(int poll)
    {
        _quota.Take();
        _broker.Publish(P0, 0);
        _broker.Publish(P0, 1);
        _broker.Publish(P0, 2);
        ReturnAt(poll, committed: 0);

        Deliveries().Should().Equal(0, 1, 2);
        _broker.Paused.Should().BeEmpty();
    }

    [Fact]
    public void Si_mientras_tanto_otro_consumidor_proceso_la_orden_retenida_no_se_entrega_ni_se_retrocede()
    {
        _quota.Take();
        _broker.Publish(P0, 0);
        _broker.Publish(P0, 1);
        _broker.Publish(P0, 2);
        ReturnAt(3600, committed: 2);

        Deliveries().Should().Equal([2L], "el otro confirmó la 0 y la 1");
    }

    [Fact]
    public void Un_registro_posterior_de_la_misma_particion_que_llega_pese_a_la_pausa_no_hace_perder_la_orden_retenida()
    {
        _quota.Take();
        _broker.Publish(P0, 0);
        _broker.Publish(P0, 1);
        _broker.Publish(P0, 2);
        var polls = -1;
        _broker.OnPoll = () =>
        {
            if (++polls == 1)
            {
                // Ya estaba traído antes de la pausa.
                _broker.Paused.Remove(P0);
            }
        };

        Deliveries().Should().Equal([0L, 1L, 2L], "el bróker no reentregaría la 0: el consumidor ya va por detrás de ella");
    }

    // En el sondeo indicado de la espera (el primero es el que trajo la orden), la partición se quita y vuelve a este mismo consumidor.
    private void ReturnAt(int poll, long committed)
    {
        var polls = -1;
        _broker.AfterPoll = () =>
        {
            if (++polls == poll)
            {
                _broker.Return(P0, committed);
            }
        };
    }

    private List<long> Deliveries()
    {
        var delivered = new List<long>();
        for (var i = 0; i < 10; i++)
        {
            if (_consumer.Consume(Step) is { } record)
            {
                delivered.Add(record.Offset.Value);
            }
        }

        return delivered;
    }

    [Fact]
    public void Un_registro_de_una_particion_recien_reasignada_se_rebobina_y_llega_despues()
    {
        _quota.Take();
        _broker.Publish(P0, 0);
        var polls = 0;
        _broker.OnPoll = () =>
        {
            if (++polls == 3)
            {
                // Una reasignación deja la partición sin pausa y con un registro listo.
                _broker.Publish(P1, 0);
                _broker.Paused.Remove(P1);
            }
        };

        _consumer.Consume(Step)!.TopicPartition.Should().Be(P0);
        _consumer.Consume(Step)!.TopicPartitionOffset.Should().Be(new TopicPartitionOffset(P1, 0), "no se perdió");
        _broker.Paused.Should().BeEmpty();
    }

    [Fact]
    public void Un_error_de_lectura_pasajero_durante_la_espera_no_pierde_la_orden_retenida()
    {
        _quota.Take();
        _broker.Publish(P0, 0);
        var polls = 0;
        _broker.OnPoll = () =>
        {
            if (++polls == 3)
            {
                throw Unreadable(ErrorCode.Local_Transport, fatal: false);
            }
        };

        _consumer.Consume(Step)!.Offset.Value.Should().Be(0);
    }

    [Fact]
    public void Un_error_fatal_llega_al_anfitrion_con_su_tipo_para_que_recree_el_consumidor()
    {
        _broker.OnPoll = () => throw Unreadable(ErrorCode.Local_Fatal, fatal: true);

        _consumer.Invoking(c => c.Consume(Step)).Should().Throw<ConsumeException>();
        _quota.Take();
        _consumer.Pause([P0]);
        _consumer.Invoking(c => c.Consume(Step)).Should().Throw<ConsumeException>();
    }

    [Fact]
    public void Lo_demas_del_consumidor_pasa_tal_cual()
    {
        _consumer.Assignment.Should().BeEquivalentTo([P0, P1]);
        _consumer.Invoking(c => c.Close()).Should().Throw<InvalidOperationException>("la excepción sale sin envolver").WithMessage("cerrado");
    }

    private static ConsumeException Unreadable(ErrorCode code, bool fatal) =>
        new(new ConsumeResult<byte[], byte[]>(), new Error(code, "prueba", fatal));

    /// <summary>Reloj que solo avanza cuando el consumidor falso espera.</summary>
    private sealed class Clock : TimeProvider
    {
        public TimeSpan Elapsed { get; private set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Elapsed.Ticks;

        public void Advance(TimeSpan span) => Elapsed += span;
    }

    /// <summary>El estado de un consumidor falso de dos particiones: registros, posiciones y pausas.</summary>
    private sealed class FakeBroker(Clock time)
    {
        private readonly List<ConsumeResult<string, byte[]>> _records = [];
        private readonly Dictionary<TopicPartition, long> _positions = [];
        private readonly Dictionary<TopicPartition, long> _delivered = [];
        private TimeSpan _lastPoll;

        public List<TopicPartition> Assignment { get; } = [P0, P1];

        public HashSet<TopicPartition> Paused { get; } = [];

        public HashSet<TopicPartition> PausedWhileWaiting { get; } = [];

        public TimeSpan LongestSilence { get; private set; }

        public Action? OnPoll { get; set; }

        public Action? AfterPoll { get; set; }

        public void Publish(TopicPartition partition, long offset, string type = ServiceOrderSentContract.EventType) => _records.Add(new ConsumeResult<string, byte[]>
        {
            TopicPartitionOffset = new TopicPartitionOffset(partition, offset),
            Message = new Message<string, byte[]> { Key = "k", Value = [], Headers = [new Header("ce_type", Encoding.UTF8.GetBytes(type)), new Header("ce_id", "orden"u8.ToArray())] },
        });

        public ConsumeResult<string, byte[]>? Consume(TimeSpan timeout)
        {
            var silence = time.Elapsed - _lastPoll;
            LongestSilence = silence > LongestSilence ? silence : LongestSilence;
            OnPoll?.Invoke();
            var next = _records.FirstOrDefault(r => Assignment.Contains(r.TopicPartition) && !Paused.Contains(r.TopicPartition) && r.Offset.Value >= _positions.GetValueOrDefault(r.TopicPartition));
            if (next is null)
            {
                PausedWhileWaiting.UnionWith(Paused);
                time.Advance(timeout);
            }
            else
            {
                _positions[next.TopicPartition] = next.Offset.Value + 1;
                _delivered[next.TopicPartition] = next.Offset.Value + 1;
            }

            _lastPoll = time.Elapsed;
            AfterPoll?.Invoke();
            return next;
        }

        /// <summary>Como librdkafka: detrás del último registro entregado, o sin posición si la partición aún no entregó ninguno desde que se asignó.</summary>
        public Offset Position(TopicPartition partition) => _delivered.TryGetValue(partition, out var next) ? next : Offset.Unset;

        /// <summary>La partición se quitó y volvió: sin pausa, sin posición y leyendo desde lo confirmado.</summary>
        public void Return(TopicPartition partition, long committed)
        {
            Paused.Remove(partition);
            _delivered.Remove(partition);
            _positions[partition] = committed;
        }

        public void Seek(TopicPartitionOffset to) => _positions[to.TopicPartition] = to.Offset.Value;
    }

    private class FakeConsumer : DispatchProxy
    {
        private FakeBroker _broker = null!;

        public static IConsumer<string, byte[]> Of(FakeBroker broker)
        {
            var proxy = Create<IConsumer<string, byte[]>, FakeConsumer>();
            ((FakeConsumer)(object)proxy)._broker = broker;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod!.Name)
            {
                case "Consume":
                    return _broker.Consume((TimeSpan)args![0]!);
                case "get_Assignment":
                    return _broker.Assignment.ToList();
                case "Pause":
                    _broker.Paused.UnionWith((IEnumerable<TopicPartition>)args![0]!);
                    return null;
                case "Resume":
                    _broker.Paused.ExceptWith((IEnumerable<TopicPartition>)args![0]!);
                    return null;
                case "Position":
                    return _broker.Position((TopicPartition)args![0]!);
                case "Seek":
                    _broker.Seek((TopicPartitionOffset)args![0]!);
                    return null;
                default:
                    throw new InvalidOperationException("cerrado");
            }
        }
    }
}
