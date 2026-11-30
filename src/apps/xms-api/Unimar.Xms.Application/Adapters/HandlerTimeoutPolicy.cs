using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Application.Adapters;

/// <summary>
/// Lo que un adaptador puede tardar en procesar UNA orden: cada llamada al tercero cuesta, como mucho, la espera por su turno en
/// el limitador (D-033) más el plazo de la llamada HTTP, y una orden hace hasta <paramref name="MaxCallsPerOrder"/> llamadas. Como
/// el peor caso es el producto de los máximos, el adaptador lo acota además con un tope de tiempo total por orden
/// (<paramref name="OrderTimeout"/>, D-035). El adaptador lo declara; la política de <c>HandlerTimeout</c> (D-034, D-035) lo compara
/// con el plazo del manejador.
/// </summary>
/// <param name="Adapter">Adaptador que declara el presupuesto.</param>
/// <param name="Wait">Tope de espera por el turno de cada llamada (<c>RateLimit:MaxWait</c>).</param>
/// <param name="WaitKey">Clave de configuración completa de <paramref name="Wait"/>, para el mensaje de error.</param>
/// <param name="CallTimeout">Plazo de cada llamada HTTP (<c>CallTimeout</c>).</param>
/// <param name="MaxCallsPerOrder">Llamadas HTTP que una orden puede hacer en el peor caso (al menos una).</param>
/// <param name="OrderTimeout">Tope de tiempo total de una orden (<c>OrderTimeout</c>).</param>
public sealed record ProviderCallBudget(AdapterCode Adapter, TimeSpan Wait, string WaitKey, TimeSpan CallTimeout, int MaxCallsPerOrder, TimeSpan OrderTimeout)
{
    /// <summary>Espera más plazo de UNA llamada.</summary>
    public TimeSpan Total => Wait + CallTimeout;

    /// <summary>Lo que cuestan todas las llamadas de una orden si cada una agota espera y plazo: <see cref="Total"/> × llamadas.</summary>
    public TimeSpan WorstCasePerOrder => Total * Math.Max(1, MaxCallsPerOrder);

    /// <summary>Lo más que una orden puede tardar de verdad: el menor entre el tope de la orden y el peor caso de sus llamadas.</summary>
    public TimeSpan Effective => OrderTimeout < WorstCasePerOrder ? OrderTimeout : WorstCasePerOrder;
}

/// <summary>Capacidad opcional de un módulo de adaptador (ISP): declarar cuánto puede tardar una llamada suya al tercero.</summary>
public interface IProviderCallBudgetSource
{
    /// <summary>El presupuesto de una llamada del adaptador con la configuración del host.</summary>
    ProviderCallBudget CallBudget(IServiceProvider services);
}

/// <summary>
/// Coherencia entre el plazo del manejador del bloque de mensajería (<c>Messaging:Kafka:HandlerTimeout</c>, D-034) y lo que tarda una
/// ORDEN (D-035): si el menor entre el tope de la orden y las llamadas de la orden × (espera del limitador + plazo HTTP), más un
/// margen, no cabe en el plazo del manejador, el manejador vence ANTES de que el tope de la orden falle como indisponibilidad
/// clasificada y el reintento en sitio (D-008) deja de ser limpio.
/// </summary>
public static class HandlerTimeoutPolicy
{
    /// <summary>Clave del plazo del manejador en la configuración del host.</summary>
    public const string HandlerTimeoutKey = "Messaging:Kafka:HandlerTimeout";

    /// <summary>
    /// Margen sobre lo que tarda la orden: homologación y reserva «en curso» antes de la llamada y cierre (inbox, correlación y outbox)
    /// después. Propuesta: 10 segundos, por medir.
    /// </summary>
    public static readonly TimeSpan Margin = TimeSpan.FromSeconds(10);

    /// <summary>Los problemas de coherencia (uno por adaptador incoherente), con los tres valores; vacío si son coherentes.</summary>
    public static IReadOnlyList<string> Problems(TimeSpan handlerTimeout, IEnumerable<ProviderCallBudget> budgets)
    {
        ArgumentNullException.ThrowIfNull(budgets);
        var problems = new List<string>();
        foreach (var budget in budgets)
        {
            var needed = budget.Effective + Margin;
            if (handlerTimeout <= needed)
            {
                problems.Add(
                    $"{HandlerTimeoutKey} ({handlerTimeout}) debe ser mayor que min(Xms:Adapters:{budget.Adapter}:OrderTimeout ({budget.OrderTimeout}), " +
                    $"({budget.WaitKey} ({budget.Wait}) + Xms:Adapters:{budget.Adapter}:CallTimeout ({budget.CallTimeout})) × {budget.MaxCallsPerOrder} llamadas por orden = {budget.WorstCasePerOrder}) " +
                    $"+ margen ({Margin}) = {needed}. " +
                    $"Suba {HandlerTimeoutKey} o reduzca Xms:Adapters:{budget.Adapter}:OrderTimeout, {budget.WaitKey} o CallTimeout.");
            }
        }

        return problems;
    }
}
