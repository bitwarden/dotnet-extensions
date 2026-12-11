using System.Collections.Concurrent;
using DotNet.Testcontainers.Containers;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Testcontainers.MsSql;
using Testcontainers.MySql;
using Testcontainers.PostgreSql;

namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// Supplies a database for a provider that is enabled but has no connection string: a container
/// for the server engines, a temporary file for SQLite. Each provider's database is created once
/// and shared for the rest of the process.
/// </summary>
/// <remarks>
/// Containers are never stopped here; Testcontainers' resource reaper removes them when the process
/// exits. A database that fails to start stays failed for the process, so every test that needs it
/// reports the same error rather than retrying a broken Docker setup.
/// </remarks>
internal static class TestDatabaseProvisioner
{
    /// <summary>
    /// The database created in a SQL Server container, so its connection string names one rather than
    /// leaving whoever reads it in master.
    /// </summary>
    internal const string SqlServerDatabaseName = "bwtest";

    // Testcontainers logs to stdout by default, which is where the migration tester writes its comment.
    private static readonly ILogger s_containerLogger = LoggerFactory
        .Create(logging => logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace))
        .CreateLogger("Testcontainers");

    // Pinned by digest, so a moved tag can't change what tests run against.
    private const string SqlServerImage = "mcr.microsoft.com/mssql/server@sha256:8b39805405ae65bd6342cc9e848ee8fe33f7af819b85899654610c368ebfb901"; // 2025-CU11-GDR1 (17.0.5075.4)
    private const string PostgreSqlImage = "postgres@sha256:02547253a07e6edd0c070caba1d2a019b7dc7df98b948dc9a909e1808eb77024"; // 15.1
    private const string MySqlImage = "mysql@sha256:18dee92bbc23147cf0917a26b079c7b659e1170bd03f2ccc42b91236a02fa34b"; // 8.0.43

    private static readonly ConcurrentDictionary<DatabaseProvider, Lazy<Task<string>>> s_connectionStrings = new();

    /// <summary>
    /// The connection string of the provider's shared database, created on first use.
    /// </summary>
    public static Task<string> GetConnectionStringAsync(DatabaseProvider provider)
        => s_connectionStrings.GetOrAdd(provider, static p => new Lazy<Task<string>>(() => CreateAsync(p))).Value;

    private static async Task<string> CreateAsync(DatabaseProvider provider)
    {
        switch (provider)
        {
            case DatabaseProvider.Sqlite:
                var path = Path.Combine(Path.GetTempPath(), $"bitwarden-test-{Guid.NewGuid():N}.db");
                AppDomain.CurrentDomain.ProcessExit += (_, _) =>
                {
                    foreach (var suffix in (string[])["", "-wal", "-shm", "-journal"])
                    {
                        TryDelete(path + suffix);
                    }
                };
                return $"Data Source={path}";

            case DatabaseProvider.SqlServer:
                var sqlServer = await StartAsync(new MsSqlBuilder().WithImage(SqlServerImage).WithLogger(s_containerLogger).Build());
                var builder = new SqlConnectionStringBuilder(sqlServer.GetConnectionString())
                {
                    InitialCatalog = "master",
                    TrustServerCertificate = true,
                };

                await using (var connection = new SqlConnection(builder.ConnectionString))
                {
                    await connection.OpenAsync();
                    await using var command = connection.CreateCommand();
                    command.CommandText = $"IF DB_ID(N'{SqlServerDatabaseName}') IS NULL CREATE DATABASE [{SqlServerDatabaseName}]";
                    await command.ExecuteNonQueryAsync();
                }

                builder.InitialCatalog = SqlServerDatabaseName;
                return builder.ConnectionString;

            case DatabaseProvider.PostgreSql:
                return (await StartAsync(new PostgreSqlBuilder().WithImage(PostgreSqlImage).WithLogger(s_containerLogger).Build())).GetConnectionString();

            case DatabaseProvider.MySql:
                // Root, because the image grants its other user only the one database, and isolated tests
                // create databases of their own.
                return (await StartAsync(new MySqlBuilder().WithImage(MySqlImage).WithUsername("root").WithLogger(s_containerLogger).Build())).GetConnectionString();

            default:
                throw new ArgumentOutOfRangeException(nameof(provider), provider, null);
        }
    }

    private static async Task<TContainer> StartAsync<TContainer>(TContainer container)
        where TContainer : IContainer
    {
        await container.StartAsync();
        return container;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Still open by a pooled connection; it's in the temp directory either way.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
