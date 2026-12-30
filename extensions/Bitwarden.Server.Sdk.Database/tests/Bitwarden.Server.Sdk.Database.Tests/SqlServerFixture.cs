using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace Bitwarden.Server.Sdk.Database.Tests;

public sealed class SqlServerFixture : IAsyncLifetime
{
    private const string SqlServerImage = "mcr.microsoft.com/mssql/server@sha256:8b39805405ae65bd6342cc9e848ee8fe33f7af819b85899654610c368ebfb901"; // 2025-CU11-GDR1 (17.0.5075.4)

    private readonly SemaphoreSlim _gate = new(1, 1);
    private MsSqlContainer? _container;

    public async Task<string> ConnectionStringForAsync(string databaseName)
    {
        var container = await EnsureStartedAsync();

        return new SqlConnectionStringBuilder(container.GetConnectionString())
        {
            InitialCatalog = databaseName,
            TrustServerCertificate = true,
        }.ConnectionString;
    }

    // Started on first use: xUnit builds this fixture even when every test is skipped, and building a container needs Docker.
    private async Task<MsSqlContainer> EnsureStartedAsync()
    {
        if (_container is not null)
        {
            return _container;
        }

        await _gate.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            if (_container is null)
            {
                var container = new MsSqlBuilder().WithImage(SqlServerImage).Build();
                await container.StartAsync(TestContext.Current.CancellationToken);

                // Assigned only once started, so a failed start is retried rather than cached.
                _container = container;
            }
        }
        finally
        {
            _gate.Release();
        }

        return _container;
    }

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        _gate.Dispose();

        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }
}
