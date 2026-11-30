using Serilog.Core;
using Serilog.Events;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Application.Observability;
using Unimar.Xms.Application.Resilience;

namespace Unimar.Xms.Presentation.Observability;

/// <summary>
/// CA-XMS-024: la única línea de error de un fallo (la que emite el borde, el consumidor) lleva la <b>etapa</b> de la tubería donde
/// ocurrió (<c>unimar.stage</c>, ADR-0096) y su <b>causa probable</b>. El decorador de la tubería deja la etapa en
/// <c>Exception.Data</c>; este enriquecedor la lee y no inventa nada: sin etapa, no añade propiedades. La causa es el tipo de
/// fallo reconocido, nunca el mensaje ni datos de la orden (S-34).
/// </summary>
public sealed class StageEnricher : ILogEventEnricher
{
    /// <summary>Nombre de la propiedad con la etapa.</summary>
    public const string StagePropertyName = "stage";

    /// <summary>Nombre de la propiedad con la causa probable.</summary>
    public const string CausePropertyName = "probableCause";

    /// <inheritdoc />
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        ArgumentNullException.ThrowIfNull(propertyFactory);
        if (logEvent.Exception is not { } error)
        {
            return;
        }

        var chain = Chain(error).ToList();
        var stage = chain.Select(e => e.Data[AdapterAttributes.Stage] as string).FirstOrDefault(value => value is not null);
        if (stage is null)
        {
            return;
        }

        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty(StagePropertyName, stage));
        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty(CausePropertyName, Cause(chain)));
    }

    private static IEnumerable<Exception> Chain(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException!)
        {
            yield return current;
        }
    }

    private static string Cause(IReadOnlyList<Exception> chain)
    {
        if (chain.Any(e => e is CircuitOpenException))
        {
            return "circuito-abierto";
        }

        if (chain.Any(e => e is ProviderUnavailableException))
        {
            return "tercero-no-disponible";
        }

        return chain.Any(e => e is PermanentOrderException) ? "orden-permanente" : chain[0].GetType().Name;
    }
}
