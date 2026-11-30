using Unimar.Xms.Application.Orders;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Correlation;
using Unimar.Xms.Domain.Orders;

namespace Unimar.Xms.Application.Correlation;

/// <summary>
/// Puerto de la tabla de correlación (Repository). Los cambios se confirman con <see cref="SaveChangesAsync"/> dentro de una
/// transacción corta (<see cref="IShortTransaction"/>), que en la fase de cierre comparte transacción con la marca del inbox y
/// las filas del outbox.
/// </summary>
public interface ICorrelationStore
{
    /// <summary>La correlación de la orden en el adaptador, o <c>null</c> si es la primera vez.</summary>
    Task<OrderCorrelation?> FindAsync(AdapterCode adapter, OrderId orderId, CancellationToken cancellationToken);

    /// <summary>Marca una correlación nueva para insertarla.</summary>
    void Add(OrderCorrelation correlation);

    /// <summary>Confirma los cambios pendientes.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Puerto «transacción corta» (D-027): ejecuta trabajo dentro de UNA transacción de base de datos, la confirma y la cierra. La
/// orden usa dos: reservar y registrar el resultado; la llamada al tercero corre entre ambas, SIN transacción ni conexión de base
/// abierta. Cada ejecución empieza con el contexto limpio: lo leído en una fase no se arrastra a la siguiente.
/// </summary>
public interface IShortTransaction
{
    /// <summary>Abre la transacción, ejecuta el trabajo y confirma; si el trabajo falla, la deshace.</summary>
    Task RunAsync(Func<CancellationToken, Task> work, CancellationToken cancellationToken);

    /// <summary>
    /// Como <see cref="RunAsync"/>, pero antes marca en el inbox el mensaje de la solicitud (ADR-0254 D4.2) dentro de la misma
    /// transacción: la marca y el efecto se confirman juntos. Si el mensaje ya estaba marcado, otra entrega lo resolvió: no
    /// ejecuta el trabajo y devuelve <c>false</c>.
    /// </summary>
    Task<bool> RunOnceAsync(OrderRequest request, Func<CancellationToken, Task> work, CancellationToken cancellationToken);
}
