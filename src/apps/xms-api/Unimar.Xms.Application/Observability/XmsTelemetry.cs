using System.Diagnostics;
using System.Diagnostics.Metrics;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Application.Observability;

/// <summary>
/// Atributos del adaptador en trazas, métricas, logs y mensajes. <c>unimar.adapter.code/.family/.system</c> son
/// <b>propuesta</b> a <c>unimar_arch</c> (D-006): ADR-0096 §2.1 no los incluye.
/// </summary>
public static class AdapterAttributes
{
    /// <summary>Código completo: <c>LGW-ORT-06</c>.</summary>
    public const string Code = "unimar.adapter.code";

    /// <summary>Familia (grupo): <c>LGW-ORT</c>.</summary>
    public const string Family = "unimar.adapter.family";

    /// <summary>Sistema (grupo mayor): <c>LGW</c>.</summary>
    public const string System = "unimar.adapter.system";

    /// <summary>Etapa de la tubería donde ocurrió un fallo (<c>unimar.stage</c>, ADR-0096): viaja en <c>Exception.Data</c> hasta la línea de error del borde.</summary>
    public const string Stage = "unimar.stage";

    /// <summary>Atributo y clave de baggage del localizador (ADR-0096 §2.2).</summary>
    public const string TransactionId = "unimar.transaction.id";

    /// <summary>
    /// Campo de log del localizador (ADR-0096 §2.1: <c>transactionId</c>), el mismo que deja la API en cada línea de una petición: así
    /// una consulta por <c>transactionId</c> encuentra tanto lo que entra por HTTP como lo que entra por Kafka. El atributo de traza y la
    /// clave de baggage siguen siendo <see cref="TransactionId"/>.
    /// </summary>
    public const string LogTransactionId = "transactionId";

    /// <summary>Los tres atributos como etiquetas de métrica.</summary>
    public static KeyValuePair<string, object?>[] Tags(AdapterCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return
        [
            new(Code, code.ToString()),
            new(Family, code.FamilyGroup),
            new(System, code.SystemGroup),
        ];
    }

    /// <summary>Etiqueta la actividad con los tres atributos del adaptador y deja el código en el baggage.</summary>
    public static void Apply(Activity? activity, AdapterCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (activity is null)
        {
            return;
        }

        foreach (var (key, value) in Tags(code))
        {
            activity.SetTag(key, value);
        }

        activity.AddBaggage(Code, code.ToString());
    }

    /// <summary>Ámbito de log con los atributos del adaptador y el localizador (este, con la clave <see cref="LogTransactionId"/>).</summary>
    public static IReadOnlyDictionary<string, object> LogScope(AdapterCode code, TransactionId transaction)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(transaction);
        return new Dictionary<string, object>
        {
            [Code] = code.ToString(),
            [Family] = code.FamilyGroup,
            [System] = code.SystemGroup,
            [LogTransactionId] = transaction.Value,
        };
    }
}

/// <summary>Fuente de trazas y medidor de XMS (<c>Unimar.Xms</c>); el exportador los escucha por nombre.</summary>
public static class XmsTelemetry
{
    /// <summary>Nombre de la fuente de trazas y del medidor.</summary>
    public const string SourceName = "Unimar.Xms";

    /// <summary>Fuente de trazas.</summary>
    public static readonly ActivitySource Source = new(SourceName);

    private static readonly Meter Meter = new(SourceName);

    /// <summary>
    /// Indicador <c>xms.orders.stale</c>: órdenes en curso sin resultado más allá del umbral de antigüedad, por adaptador (D-028).
    /// <paramref name="observe"/> lo lee el exportador.
    /// </summary>
    public static ObservableGauge<int> ObserveStaleOrders(Func<IEnumerable<Measurement<int>>> observe) =>
        Meter.CreateObservableGauge("xms.orders.stale", observe, "{order}", "Órdenes en curso sin resultado más allá del umbral de antigüedad.");

    /// <summary>Órdenes con desenlace, por adaptador y resultado (<c>accepted</c>, <c>rejected</c>).</summary>
    public static readonly Counter<long> OrdersProcessed =
        Meter.CreateCounter<long>("xms.orders.processed", "{order}", "Órdenes procesadas, por adaptador y desenlace.");

    /// <summary>
    /// Mensajes descartados por la guardia de versión (RF-XMS-002), por adaptador y motivo (<see cref="DiscardReason"/>: <c>stale</c>,
    /// versión igual o menor; <c>cancelled</c>, la orden ya fue anulada).
    /// </summary>
    public static readonly Counter<long> OrdersDiscarded =
        Meter.CreateCounter<long>("xms.orders.discarded", "{order}", "Mensajes descartados por versión igual o menor o por orden ya anulada.");

    /// <summary>Atributo con el motivo del descarte en <see cref="OrdersDiscarded"/>.</summary>
    public const string DiscardReason = "xms.discard.reason";

    /// <summary>
    /// Duración de cada fase con transacción de una orden (D-029), por adaptador y fase (<c>reserve</c> = fase 1, <c>close</c> = fase 3):
    /// de pedir la conexión al pool hasta confirmar. La llamada al tercero (fase 2) no cuenta: corre sin conexión.
    /// </summary>
    public static readonly Histogram<double> OrderPhaseDuration =
        Meter.CreateHistogram<double>("xms.order.phase.duration", "s", "Duración de las fases con transacción de una orden (reservar y cerrar).");

    /// <summary>
    /// Transacciones cortas de base de datos abiertas en este instante (D-029). Mientras se llama al tercero la orden no aporta
    /// ninguna: bajo carga el valor sube con las fases 1 y 3 y baja a cero, no crece con la latencia del tercero.
    /// </summary>
    public static readonly UpDownCounter<long> OpenTransactions =
        Meter.CreateUpDownCounter<long>("xms.db.transactions.open", "{transaction}", "Transacciones cortas de base de datos abiertas ahora.");

    /// <summary>Registra la duración de una fase con transacción, medida desde <paramref name="startedAt"/> (<see cref="Stopwatch.GetTimestamp"/>).</summary>
    public static void RecordPhase(AdapterCode adapter, string phase, long startedAt)
    {
        var tags = new List<KeyValuePair<string, object?>>(AdapterAttributes.Tags(adapter)) { new("xms.phase", phase) };
        OrderPhaseDuration.Record(Stopwatch.GetElapsedTime(startedAt).TotalSeconds, [.. tags]);
    }

    /// <summary>Llamadas HTTP al tercero, por adaptador, llamada interna y desenlace.</summary>
    public static readonly Counter<long> ProviderCalls =
        Meter.CreateCounter<long>("xms.provider.calls", "{call}", "Llamadas al tercero, por llamada interna y desenlace.");

    /// <summary>
    /// Consumidores detenidos ahora mismo a la espera de cupo de llamadas al tercero, por adaptador: 1 mientras hay una orden (o un reintento) esperando
    /// y las demás detrás; 0 si no.
    /// </summary>
    public static readonly UpDownCounter<long> OrdersWaitingQuota =
        Meter.CreateUpDownCounter<long>("xms.orders.quota.waiting", "{order}", "Órdenes detenidas ahora a la espera de cupo de llamadas al tercero.");

    /// <summary>Lo que esperó cada orden por cupo de llamadas al tercero, por adaptador; solo cuenta las que esperaron.</summary>
    public static readonly Histogram<double> OrderQuotaWait =
        Meter.CreateHistogram<double>("xms.orders.quota.wait", "s", "Espera de una orden por cupo de llamadas al tercero.");

    /// <summary>
    /// Órdenes aceptadas de las que XMS no conoce el número de ORT (B-15): alerta a soporte (CA-XMS-016). No cuenta el reenvío ni la
    /// anulación a los que el tercero responde sin repetir un número ya conocido.
    /// </summary>
    public static readonly Counter<long> AcceptedWithoutNumber =
        Meter.CreateCounter<long>("xms.orders.accepted_without_number", "{order}", "Aceptaciones del tercero sin número de orden.");
}
