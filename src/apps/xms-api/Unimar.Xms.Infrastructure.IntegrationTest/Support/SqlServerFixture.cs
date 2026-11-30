using DotNet.Testcontainers.Builders;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;
using Unimar.Xms.Infrastructure.Persistence;

namespace Unimar.Xms.Infrastructure.IntegrationTest.Support;

/// <summary>
/// UN SQL Server 2022 por colección con la base <c>unimar_xms</c> migrada como lo hace quien despliega
/// (<see cref="XmsDatabaseMigrator"/>). Sin Docker no falla: cada prueba se salta con el motivo.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    /// <summary>La misma imagen que las pruebas de MDM y SIL.</summary>
    public const string Image = "mcr.microsoft.com/mssql/server:2022-latest";

    private MsSqlContainer? _container;

    public string ConnectionString { get; private set; } = string.Empty;

    public bool IsAvailable { get; private set; }

    public string UnavailableReason { get; private set; } = "contenedor no iniciado";

    public async ValueTask InitializeAsync()
    {
        try
        {
            _container = new MsSqlBuilder(Image).Build();
            await _container.StartAsync();
            ConnectionString = new SqlConnectionStringBuilder(_container.GetConnectionString()) { InitialCatalog = "unimar_xms" }.ConnectionString;
            await using var context = CreateContext();
            await XmsDatabaseMigrator.MigrateAsync(context);
            IsAvailable = true;
        }
        catch (Exception ex) when (ex is DockerUnavailableException or SqlException or InvalidOperationException or HttpRequestException)
        {
            UnavailableReason = $"Docker/SQL Server no disponible: {ex.GetType().Name}: {ex.Message.Split('\n', 2)[0].Trim()}";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    public XmsDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<XmsDbContext>().UseSqlServer(ConnectionString, XmsDbContext.ConfigureSqlServer).Options);
}

[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SqlServer";
}
