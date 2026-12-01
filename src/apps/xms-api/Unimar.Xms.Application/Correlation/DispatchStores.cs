using Unimar.Xms.Domain.Correlation;

namespace Unimar.Xms.Application.Correlation;

/// <summary>Los envíos recibidos de SIL (D-058): se guardan en la fase 1 y los lee la anulación.</summary>
public interface IDispatchStore
{
    /// <summary>El envío con ese <c>ce_id</c>, o <c>null</c>.</summary>
    Task<DispatchRecord?> FindAsync(Guid dispatchId, CancellationToken cancellationToken);

    /// <summary>Añade el envío a la unidad de trabajo; lo confirma el <c>SaveChanges</c> de la transacción corta.</summary>
    void Add(DispatchRecord dispatch);
}

/// <summary>Los resultados de las anulaciones por clave de idempotencia (ADR-0304 D8.5).</summary>
public interface ICancellationStore
{
    /// <summary>El resultado guardado para la clave, o <c>null</c>.</summary>
    Task<CancellationRecord?> FindAsync(string idempotencyKey, CancellationToken cancellationToken);

    /// <summary>Añade el resultado a la unidad de trabajo.</summary>
    void Add(CancellationRecord cancellation);
}
