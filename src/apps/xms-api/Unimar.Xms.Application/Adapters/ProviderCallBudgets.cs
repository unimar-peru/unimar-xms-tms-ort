namespace Unimar.Xms.Application.Adapters;

/// <summary>
/// Los presupuestos de orden (llamadas por orden y tope de tiempo, D-035) de los adaptadores ENCENDIDOS que los declaran
/// (<see cref="IProviderCallBudgetSource"/>); un adaptador apagado, o que no lo declara, no aporta ninguno.
/// </summary>
/// <param name="modules">Módulos de adaptador registrados en el host.</param>
/// <param name="settings">Configuración de los adaptadores, para saber cuáles están encendidos.</param>
/// <param name="services">Servicios del host con que cada módulo lee su configuración.</param>
public sealed class ProviderCallBudgets(IEnumerable<IAdapterModule> modules, AdapterSettingsCatalog settings, IServiceProvider services)
{
    /// <summary>Un presupuesto por adaptador encendido que lo declara.</summary>
    public IReadOnlyList<ProviderCallBudget> OfEnabledAdapters()
    {
        var enabled = settings.Enabled().ToHashSet();
        return [.. modules.Where(module => enabled.Contains(module.Code)).OfType<IProviderCallBudgetSource>().Select(source => source.CallBudget(services))];
    }
}
