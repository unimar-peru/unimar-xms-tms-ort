using Unimar.Shells.Net.Factory.Interfaces;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Domain.Common;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Translation;

/// <summary>
/// Elige la plantilla de tramos con la Factory (D-052) y exige <b>exactamente una</b>: la Factory devuelve un arreglo y no desempata.
/// Cero plantillas es un rechazo previo de negocio (<c>ort06.operation.unsupported</c>, nombra el tipo); más de una es una falla de
/// configuración (reglas que se solapan) y se lanza como excepción, no se rechaza la orden.
/// </summary>
public sealed class RouteTemplateSelector(IFactory factory)
{
    /// <summary>Código del rechazo por un tipo de operación sin plantilla.</summary>
    public const string UnsupportedCode = "ort06.operation.unsupported";

    /// <summary>Solo el tipo de operación sin plantilla: lo comparte la validación temprana y la selección.</summary>
    public static Error Unsupported(OperationProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new Error(UnsupportedCode, $"El tipo de operación {profile.Describe()} no está soportado por LGW-ORT-06: solo EXPO con contenedores.", "tipoOperacion");
    }

    /// <summary>La plantilla de la orden, o el rechazo si ninguna aplica.</summary>
    /// <exception cref="InvalidOperationException">Más de una regla aplica: las reglas de <see cref="Ort06RouteRules"/> se solapan.</exception>
    public Result<IRouteTemplate> Select(HomologatedOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var templates = factory.Create<HomologatedOrder, IRouteTemplate>(order);
        return templates.Length switch
        {
            0 => Result<IRouteTemplate>.Failure(Unsupported(order.Profile)),
            1 => Result<IRouteTemplate>.Success(templates[0]),
            _ => throw new InvalidOperationException(
                $"Las reglas de plantillas de tramos se solapan: {templates.Length} plantillas aplican a {order.Profile.Describe()} ({string.Join(", ", templates.Select(t => t.GetType().Name))})."),
        };
    }
}
