using System.Diagnostics;
using Serilog.Core;
using Serilog.Events;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Presentation.Observability;

/// <summary>
/// PROPUESTA (D-006): añade el código del adaptador a la línea de log cuando el contexto lo trae. Lee el atributo
/// <c>unimar.adapter.code</c> del baggage o de las etiquetas de la actividad en curso; sin código, no hace nada (es
/// opcional). Solo emite un código válido (<see cref="AdapterCode"/>), nunca el texto crudo. Este atributo NO es estándar:
/// ADR-0096 §2.1 no lo incluye y su adición es una propuesta a <c>unimar_arch</c>.
/// </summary>
public sealed class AdapterCodeEnricher : ILogEventEnricher
{
    /// <summary>Atributo OpenTelemetry y clave de baggage del código del adaptador (propuesta).</summary>
    public const string TagName = "unimar.adapter.code";

    /// <summary>Nombre de la propiedad en el registro.</summary>
    public const string PropertyName = "adapterCode";

    /// <summary>Nombre de la propiedad con la familia (<c>LGW-ORT</c>), para filtrar por prefijo.</summary>
    public const string FamilyPropertyName = "adapterFamily";

    /// <summary>Nombre de la propiedad con el sistema (<c>LGW</c>), para filtrar por prefijo.</summary>
    public const string SystemPropertyName = "adapterSystem";

    /// <inheritdoc />
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        ArgumentNullException.ThrowIfNull(propertyFactory);

        var activity = Activity.Current;
        var raw = activity?.GetBaggageItem(TagName) ?? activity?.GetTagItem(TagName) as string;
        var code = AdapterCode.Create(raw);
        if (code.IsFailure)
        {
            return;
        }

        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty(PropertyName, code.Value.ToString()));
        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty(FamilyPropertyName, code.Value.FamilyGroup));
        logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty(SystemPropertyName, code.Value.SystemGroup));
    }
}
