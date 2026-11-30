using Unimar.Shells.Net.Bootstrapper.Interface;
using Unimar.Xms.Application;
using Unimar.Xms.Application.Adapters;

namespace Unimar.Xms.Presentation.Bootstrapping;

/// <summary>Capa Application: configuración de adaptadores (<c>Xms:Adapters:*</c>), registro, tubería y manejadores.</summary>
public sealed class ApplicationBootstrapper(IServiceCollection services, IConfiguration configuration) : IBootstrapper<IServiceCollection>
{
    /// <inheritdoc />
    public IServiceCollection? Result { get; private set; } = services;

    /// <inheritdoc />
    public void Run()
    {
        ArgumentNullException.ThrowIfNull(Result);
        var options = configuration.GetSection(XmsOptions.SectionName).Get<XmsOptions>() ?? new XmsOptions();
        Result.AddSingleton(options);
        Result.AddXmsApplication();
    }
}
