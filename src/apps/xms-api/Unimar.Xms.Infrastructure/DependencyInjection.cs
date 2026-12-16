using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Application.Correlation;
using Unimar.Xms.Application.Health;
using Unimar.Xms.Application.Homologation;
using Unimar.Xms.Application.Pipeline;
using Unimar.Xms.Infrastructure.Homologation;
using Unimar.Xms.Infrastructure.Messaging;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure;

/// <summary>Registro de la capa de infraestructura de XMS.</summary>
public static class DependencyInjection
{
    /// <summary>Clave de la cadena de conexión en <c>ConnectionStrings</c>.</summary>
    public const string ConnectionStringName = "Xms";

    /// <summary>
    /// Registra la base de XMS, el almacén de correlación y la mensajería. Sin
    /// <c>ConnectionStrings:Xms</c> la app solo expone salud; si algún adaptador está encendido, falla de inmediato. NO aplica
    /// migraciones (es del <c>Unimar.Xms.Migrator</c>).
    /// </summary>
    public static IServiceCollection AddXmsInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // Sink de LoggerAspect (D-044): el SerilogLogger de la shell 1.1.0, que escribe por el Serilog.ILogger del host cuando el
        // contenedor lo tiene (G-088). Es el mismo registro que AddLogger<SerilogLogger>(), pero con la clave del marcador
        // IXmsLogger para que Application no referencie el paquete de Serilog.
        services.AddKeyedTransient<Unimar.Shells.Net.Aop.Aspects.ILogger, Unimar.Shells.Net.Aop.Aspects.Logger.Serilog.SerilogLogger>(
            typeof(Application.Aop.IXmsLogger));
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            RequireNoEnabledAdapter(configuration);
            services.AddScoped<ICorrelationStore, UnconfiguredCorrelationStore>();
            services.AddScoped<IStaleOrderReader, UnconfiguredStaleOrderReader>();
            services.AddScoped<IResultPublisher, UnconfiguredResultPublisher>();
            services.AddScoped<IShortTransaction, UnconfiguredShortTransaction>();
            services.AddScoped<IDispatchStore, UnconfiguredDispatchStore>();
            services.AddScoped<ICancellationStore, UnconfiguredCancellationStore>();
            services.AddSingleton<IEquivalenceCatalog, UnconfiguredEquivalenceCatalog>();
            services.AddSingleton<ILocationDirectory, UnconfiguredLocationDirectory>();
            services.AddScoped<ILocationProjectionStore, UnconfiguredLocationProjectionStore>();
            services.AddSingleton<IPartyMappings, UnconfiguredPartyMappings>();
            return services;
        }

        services.AddDbContext<XmsDbContext>(options => options.UseSqlServer(connectionString, XmsDbContext.ConfigureSqlServer));
        services.AddScoped<ICorrelationStore, EfCorrelationStore>();
        services.AddScoped<IStaleOrderReader, EfStaleOrderReader>();
        services.AddScoped<IDispatchStore, EfDispatchStore>();
        services.AddScoped<ICancellationStore, EfCancellationStore>();
        services.AddScoped<IRetentionPurge, EfRetentionPurge>();
        services.AddHostedService<RetentionSweeper>();
        services.AddSingleton<IReadinessProbe, SqlReadinessProbe>();
        services.AddHostedService<StaleOrderWatchdog>();
        services.AddSingleton<IEquivalenceCatalog, EfEquivalenceCatalog>();
        services.AddSingleton<ILocationDirectory, EfLocationDirectory>();
        services.AddScoped<ILocationProjectionStore, EfLocationProjectionStore>();
        services.AddSingleton(PartyMappingTables.Default);
        services.AddSingleton<IPartyMappings, EfPartyMappings>();
        services.AddXmsMessaging(configuration);
        return services;
    }

    private static void RequireNoEnabledAdapter(IConfiguration configuration)
    {
        var options = configuration.GetSection(XmsOptions.SectionName).Get<XmsOptions>() ?? new XmsOptions();
        var enabled = new AdapterSettingsCatalog(options).Enabled();
        if (enabled.Count > 0)
        {
            throw new InvalidOperationException(
                $"Falta ConnectionStrings:{ConnectionStringName}: los adaptadores encendidos ({string.Join(", ", enabled)}) necesitan la base de XMS.");
        }
    }
}
