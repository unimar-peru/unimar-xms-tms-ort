using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Unimar.Xms.Application;
using Unimar.Xms.Application.Adapters;
using Unimar.Xms.Domain.Adapters;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure.Test;

internal sealed class FakeModule(AdapterCode code) : IAdapterModule
{
    public AdapterCode Code => code;

    public AdapterComponents Create(IServiceProvider services) =>
        new(null!, null!, null!, null!, null!, null!, null!);
}

internal static class TestHost
{
    public static readonly AdapterCode Eco = AdapterCode.Parse("ECO-TST-00");

    /// <summary>Configuración en memoria; una base ficticia que nunca se abre.</summary>
    public static IConfiguration Config(bool withDatabase, bool ecoEnabled, string? kafka = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Xms:Adapters:ECO-TST-00:Enabled"] = ecoEnabled ? "true" : "false",
            ["Messaging:Kafka:BootstrapServers"] = kafka,
        };
        if (withDatabase)
        {
            values["ConnectionStrings:Xms"] = "Server=nunca-se-abre;Database=x;Integrated Security=true;TrustServerCertificate=true";
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    public static ServiceCollection Services(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(configuration.GetSection(XmsOptions.SectionName).Get<XmsOptions>() ?? new XmsOptions());
        services.AddXmsApplication();
        services.AddSingleton<IAdapterModule>(new FakeModule(Eco));
        services.AddSingleton<Serilog.ILogger>(Serilog.Core.Logger.None); // lo registra UseSerilog en el host real
        services.AddXmsInfrastructure(configuration);
        return services;
    }

    public static XmsDbContext Context() =>
        new(new DbContextOptionsBuilder<XmsDbContext>()
            .UseSqlServer("Server=nunca-se-abre;Database=x;Integrated Security=true;TrustServerCertificate=true", XmsDbContext.ConfigureSqlServer)
            .Options);
}
