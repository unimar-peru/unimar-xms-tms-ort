using Unimar.Shells.Net.Messaging;
using Unimar.Shells.Net.Messaging.Kafka;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Resilience;

namespace Unimar.Xms.Infrastructure.Messaging;

/// <summary>
/// Clasificador de fallos del consumo de XMS (D-008): lo permanente va a la DLQ sin reintentos; la indisponibilidad del
/// tercero y el circuito abierto son <b>infraestructura</b> (no cuentan contra el techo de la orden y pausan el consumo);
/// el resto lo decide el clasificador del bloque (fallo de la orden: reintento en sitio).
/// </summary>
internal sealed class XmsFailureClassifier(IEnumerable<IInfrastructureFailureDetector> detectors) : IMessageFailureClassifier
{
    private const int MaxChainLength = 64;

    private readonly MessageFailureClassifier _inner = new(detectors);

    public MessageFailureKind Classify(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var chain = Flatten(error).ToList();
        if (chain.Any(e => e is PermanentOrderException))
        {
            return MessageFailureKind.Permanent;
        }

        return chain.Any(e => e is ProviderUnavailableException or CircuitOpenException)
            ? MessageFailureKind.Infrastructure
            : _inner.Classify(error);
    }

    private static IEnumerable<Exception> Flatten(Exception error)
    {
        var pending = new Stack<Exception>([error]);
        var seen = new HashSet<Exception>();
        while (pending.Count > 0 && seen.Count < MaxChainLength)
        {
            var current = pending.Pop();
            if (!seen.Add(current))
            {
                continue;
            }

            yield return current;
            foreach (var inner in current is AggregateException aggregate ? aggregate.InnerExceptions : [.. new[] { current.InnerException }.OfType<Exception>()])
            {
                pending.Push(inner);
            }
        }
    }
}
