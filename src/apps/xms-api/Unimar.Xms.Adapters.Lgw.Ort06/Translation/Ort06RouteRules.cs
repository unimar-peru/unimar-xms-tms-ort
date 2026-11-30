using Unimar.Shells.Net.Factory.Impl;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;

namespace Unimar.Xms.Adapters.Lgw.Ort06.Translation;

/// <summary>
/// La fuente de reglas de la Factory (Unimar.Shells.Net.Factory): para el modelo homologado de la orden, qué plantilla de tramos
/// aplica. Es el único lugar donde se decide (D-052). Hoy una sola regla: exportación con contenedores → embarque de contenedores.
/// La Factory devuelve un arreglo y no desempata: <see cref="RouteTemplateSelector"/> exige exactamente una.
/// </summary>
public sealed class Ort06RouteRules : AbstractFactorySetupSource
{
    /// <summary>Declara las reglas; los predicados viven en <see cref="RoutePredicates"/>.</summary>
    public Ort06RouteRules()
    {
        For<HomologatedOrder, IRouteTemplate>().Create<ExportFclTemplate>().When(order => RoutePredicates.IsContainerExport(order.Profile));
    }
}
