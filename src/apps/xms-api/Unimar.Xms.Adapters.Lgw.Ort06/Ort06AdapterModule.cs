using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Unimar.Shells.Net.Factory.Installer.Extensions;
using Unimar.Shells.Net.Factory.Interfaces;
using Unimar.Shells.Net.Resilience;
using Unimar.Xms.Adapters.Lgw.Ort06.Homologation;
using Unimar.Xms.Adapters.Lgw.Ort06.Translation;
using Unimar.Xms.Adapters.Lgw.Ort06.Validation;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Resilience;
using Unimar.Xms.Domain.Adapters;

namespace Unimar.Xms.Adapters.Lgw.Ort06;

/// <summary>
/// Módulo del adaptador <c>LGW-ORT-06</c>: arma las siete piezas de la tubería (validar, homologar, verificar con LOGAWARE,
/// traducir, sesión LO-01, llamar, clasificar). Apagado por omisión: sin <c>Enabled</c> no pide credenciales ni URL.
/// </summary>
public sealed class Ort06AdapterModule : IAdapterModule, IProviderCallBudgetSource
{
    /// <summary>
    /// Llamadas HTTP que una orden hace en el peor caso (D-035). Con la sesión fría: LO-01 (sesión), CLI-01 (comprobar el cliente),
    /// PRO-01 (comprobar el transportista, si la orden lo trae, D-061) y ORT-06 = 4. Con la sesión vigente pero rechazada por LOGAWARE: la
    /// primera llamada que la descubre (401), LO-01 (renovar el token) y su reenvío, más las otras dos = 5. Un token recién emitido no se
    /// rechaza, así que 5 es el techo; si LOGAWARE lo desmintiera, lo cubre el <c>OrderTimeout</c>, que no depende de este conteo.
    /// </summary>
    public const int MaxCallsPerOrder = 5;

    /// <inheritdoc />
    public AdapterCode Code => AdapterCatalog.LogawareOrt06;

    /// <inheritdoc />
    public ProviderCallBudget CallBudget(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var settings = services.GetRequiredService<AdapterSettingsCatalog>().For(Code);
        var options = services.GetRequiredService<Ort06Options>();
        return new ProviderCallBudget(Code, options.RateLimit.MaxWait, $"Xms:Adapters:{Code}:RateLimit:MaxWait", settings.CallTimeout, MaxCallsPerOrder, settings.OrderTimeout);
    }

    /// <inheritdoc />
    public AdapterComponents Create(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var settings = services.GetRequiredService<AdapterSettingsCatalog>().For(Code);
        if (!settings.Enabled)
        {
            return DisabledAdapter.Components();
        }

        var options = services.GetRequiredService<Ort06Options>();
        var runtime = new LogawareRuntime(Code, options, settings.CallTimeout)
        {
            Time = services.GetRequiredService<TimeProvider>(),
            Secrets = services.GetService<ISecretResolver>() ?? EnvironmentFileSecretResolver.Default,
            Catalog = LogawareErrorCatalog.With(Ort06ErrorRules.Rules),
            Breaker = services.GetRequiredService<IKeyedCircuitBreaker>(),
            RateLimiter = services.GetRequiredService<ICallRateLimiter>(),
            RateLimitPause = services.GetRequiredService<IRateLimitPause>(),
            Quota = services.GetRequiredKeyedService<CallQuota>(Code.Value),
            Logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Unimar.Xms.Adapters.Lgw.RateLimiting"),
        };
        var connection = LogawareConnection.Create(runtime, services);
        return new AdapterComponents(
            new Ort06Validator(options),
            new Ort06Homologator(
                new Ort06Sources(services.GetRequiredService<IEquivalenceCatalog>(), services.GetRequiredService<ILocationDirectory>(), services.GetRequiredService<IPartyMappings>()),
                options),
            new Ort06Prechecker(new Ort06Directories(connection.Customers, connection.Carriers)),
            Ort06Translator.Create(services.GetRequiredService<IFactory>()),
            connection.Session,
            new Ort06Gateway(connection.Api, runtime, services.GetRequiredService<ILogger<Ort06Gateway>>()),
            connection.Classifier)
        {
            OwnsCircuitBreaker = true,
        };
    }
}

/// <summary>Alta del adaptador <c>LGW-ORT-06</c> en el host.</summary>
public static class Ort06AdapterExtensions
{
    /// <summary>
    /// Registra el módulo con su configuración (<c>Xms:Adapters:LGW-ORT-06:*</c>, ya enlazada por el host). El adaptador solo
    /// consume si <c>Enabled</c> es verdadero; las credenciales llegan por referencia (<c>env:</c>, <c>file:</c>), nunca por valor.
    /// </summary>
    public static IServiceCollection AddLogawareOrt06Adapter(this IServiceCollection services, Ort06Options options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        services.TryAddSingleton(options);

        // Limitador de llamadas de la shell Resilience (D-033, D-045): la clave es el código del adaptador y sus valores son
        // Xms:Adapters:LGW-ORT-06:RateLimit.
        services.AddKeyedCallRateLimiter();
        services.ConfigureCallRateLimiter(AdapterCatalog.LogawareOrt06.Value, limiter => Copy(options.RateLimit, limiter));
        // Cupo de llamadas por hora: uno por adaptador, el mismo que mira el consumidor de Kafka antes de entregar una orden. Una llamada contada
        // sale, como mucho, tras la espera del limitador y el plazo HTTP.
        services.TryAddKeyedSingleton(AdapterCatalog.LogawareOrt06.Value, (provider, _) => new CallQuota(
            options.Quota,
            new CallProfile(
                Ort06AdapterModule.MaxCallsPerOrder,
                options.RateLimit.MaxWait + provider.GetRequiredService<AdapterSettingsCatalog>().For(AdapterCatalog.LogawareOrt06).CallTimeout),
            provider.GetRequiredService<TimeProvider>()));
        // Sesión de LO-01 del adaptador en la shell Sessions (D-049): el código del adaptador es el nombre de la sesión.
        services.AddLogawareSession(AdapterCatalog.LogawareOrt06, options);
        services.AddRouteTemplates();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAdapterModule, Ort06AdapterModule>());
        return services;
    }

    /// <summary>
    /// Selección de la plantilla de tramos con Unimar.Shells.Net.Factory (D-052): la fuente de reglas y cada plantilla, registrada
    /// bajo su tipo concreto (la Factory lo pide así). La fuente va con <c>TryAddEnumerable</c>: registrar el adaptador dos veces no
    /// duplica la regla, que haría aplicar dos plantillas a la vez.
    /// </summary>
    private static void AddRouteTemplates(this IServiceCollection services)
    {
        services.AddFactory(factory => factory.AddTransient<IRouteTemplate, ExportFclTemplate>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IFactorySetupSource, Ort06RouteRules>());
    }

    private static void Copy(CallRateLimiterOptions from, CallRateLimiterOptions to)
    {
        to.PermitsPerSecond = from.PermitsPerSecond;
        to.Burst = from.Burst;
        to.MaxWait = from.MaxWait;
        to.DefaultPause = from.DefaultPause;
        to.MaxPause = from.MaxPause;
    }
}
