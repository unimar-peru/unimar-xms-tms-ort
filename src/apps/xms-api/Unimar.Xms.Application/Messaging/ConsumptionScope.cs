using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Application.Messaging;

/// <summary>
/// Qué adaptador y qué transacción gobiernan el mensaje que se está consumiendo. El bloque de mensajería resuelve un solo
/// manejador por tipo de mensaje y no le dice al manejador de qué grupo viene; el host (Infrastructure) fija aquí el
/// adaptador del grupo antes de entregar y el manejador lo lee. Candidato a pedir a <c>unimar-shells</c>: el grupo en
/// <c>IntegrationMessageContext</c>.
/// </summary>
public interface IConsumptionScope
{
    /// <summary>Adaptador del grupo de consumo en curso; falla si no hay consumo en curso.</summary>
    AdapterCode Adapter { get; }

    /// <summary>Localizador del mensaje en consumo: el adoptado de las cabeceras o, si no traían uno válido, el acuñado al entrar; <c>null</c> fuera de un consumo.</summary>
    TransactionId? Transaction { get; }

    /// <summary>Entra al ámbito de un mensaje; al liberar el resultado se restaura el anterior.</summary>
    IDisposable Enter(AdapterCode adapter, TransactionId? transaction);
}

/// <summary>Implementación sobre <see cref="AsyncLocal{T}"/>: el ámbito viaja con el flujo asíncrono del mensaje.</summary>
public sealed class ConsumptionScope : IConsumptionScope
{
    private static readonly AsyncLocal<Frame?> Current = new();

    /// <inheritdoc />
    public AdapterCode Adapter =>
        Current.Value?.Adapter ?? throw new InvalidOperationException("No hay un mensaje en consumo: el adaptador del grupo no está fijado.");

    /// <inheritdoc />
    public TransactionId? Transaction => Current.Value?.Transaction;

    /// <inheritdoc />
    public IDisposable Enter(AdapterCode adapter, TransactionId? transaction)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        var previous = Current.Value;
        Current.Value = new Frame(adapter, transaction);
        return new Restore(previous);
    }

    private sealed record Frame(AdapterCode Adapter, TransactionId? Transaction);

    private sealed class Restore(Frame? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}
