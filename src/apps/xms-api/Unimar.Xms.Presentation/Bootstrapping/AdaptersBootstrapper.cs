using Unimar.Shells.Net.Bootstrapper.Interface;
using Unimar.Xms.Adapters.Eco.Tst00;
using Unimar.Xms.Adapters.Lgw.Ort06;
using Unimar.Xms.Application.Adapters;

namespace Unimar.Xms.Presentation.Bootstrapping;

/// <summary>
/// Adaptadores del host: cada uno aporta su módulo y solo consume si su sección <c>Xms:Adapters:&lt;CÓDIGO&gt;</c> lo
/// enciende. El host es la raíz de composición y por eso conoce los adaptadores; las capas internas no.
/// </summary>
public sealed class AdaptersBootstrapper(IServiceCollection services, IConfiguration configuration) : IBootstrapper<IServiceCollection>
{
    /// <inheritdoc />
    public IServiceCollection? Result { get; private set; } = services;

    /// <inheritdoc />
    public void Run()
    {
        ArgumentNullException.ThrowIfNull(Result);
        Result.AddEchoAdapter();
        Result.AddLogawareOrt06Adapter(configuration.GetSection($"{XmsOptions.SectionName}:Adapters:{AdapterCatalog.LogawareOrt06}").Get<Ort06Options>() ?? new Ort06Options());
    }
}
