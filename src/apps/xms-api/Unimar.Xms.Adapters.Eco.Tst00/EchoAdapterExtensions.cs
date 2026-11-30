using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Unimar.Xms.Application.Adapters;

namespace Unimar.Xms.Adapters.Eco.Tst00;

/// <summary>Alta del adaptador de eco en el host.</summary>
public static class EchoAdapterExtensions
{
    /// <summary>Registra el módulo; el adaptador solo consume si <c>Xms:Adapters:ECO-TST-00:Enabled</c> es verdadero.</summary>
    public static IServiceCollection AddEchoAdapter(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAdapterModule, EchoAdapterModule>());
        return services;
    }
}
