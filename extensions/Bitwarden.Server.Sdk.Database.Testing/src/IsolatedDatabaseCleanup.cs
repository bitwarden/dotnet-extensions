using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// Drops the databases <see cref="IsolatedDatabases"/> handed out when the services holding it are
/// disposed.
/// </summary>
/// <remarks>
/// Databases are dropped through the <see cref="DbContext"/> types registered for them, which know
/// their own provider, so this package needs no database drivers of its own. The services being
/// disposed can no longer resolve anything, so the contexts come from a copy built for the purpose.
/// SQL Server databases and SQLite files are then dropped directly as well, because code that reads
/// <see cref="TestDatabase"/> often has no <see cref="DbContext"/> for them; PostgreSQL and MySQL ones
/// without a context are left for the container's removal.
/// </remarks>
internal sealed class IsolatedDatabaseCleanup : IAsyncDisposable
{
    private readonly ServiceDescriptor[] _registrations;
    private readonly IsolatedDatabases _databases;

    public IsolatedDatabaseCleanup(IEnumerable<ServiceDescriptor> registrations, IsolatedDatabases databases)
    {
        _registrations = registrations.Where(d => d.ServiceType != typeof(IsolatedDatabaseCleanup)).ToArray();
        _databases = databases;
    }

    public async ValueTask DisposeAsync()
    {
        var names = _databases.DatabaseNames.ToArray();
        if (names.Length == 0)
        {
            return;
        }

        IServiceCollection services = new ServiceCollection();
        foreach (var registration in _registrations)
        {
            services.Add(registration);
        }

        await using var serviceProvider = services.BuildServiceProvider();
        var contextTypes = _registrations
            .Where(d => !d.IsKeyedService && typeof(DbContext).IsAssignableFrom(d.ServiceType))
            .Select(d => d.ServiceType)
            .Distinct();

        var failures = new List<Exception>();
        foreach (var contextType in contextTypes)
        {
            try
            {
                await using var scope = serviceProvider.CreateAsyncScope();
                var context = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
                var connectionString = context.Database.GetConnectionString();

                // Only drop what was created for these services, never a database a registration
                // pointed somewhere else.
                if (connectionString is not null && names.Any(connectionString.Contains))
                {
                    await context.Database.EnsureDeletedAsync();
                }
            }
            catch (Exception ex)
            {
                // Keep dropping the rest.
                failures.Add(ex);
            }
        }

        try
        {
            await DropDirectlyAsync(_databases.Server, names);
        }
        catch (Exception ex)
        {
            failures.Add(ex);
        }

        if (failures.Count > 0)
        {
            throw new AggregateException(
                $"Couldn't drop every isolated test database ({string.Join(", ", names)}).", failures);
        }
    }

    private static async Task DropDirectlyAsync(TestDatabase server, IReadOnlyList<string> names)
    {
        switch (server.Provider)
        {
            case DatabaseProvider.SqlServer:
                var builder = new SqlConnectionStringBuilder(server.ConnectionString) { InitialCatalog = "master" };
                await using (var connection = new SqlConnection(builder.ConnectionString))
                {
                    await connection.OpenAsync();
                    foreach (var name in names)
                    {
                        await using var command = connection.CreateCommand();
                        command.CommandText = """
                            IF DB_ID(@name) IS NOT NULL
                            BEGIN
                                DECLARE @sql nvarchar(max) =
                                    N'ALTER DATABASE ' + QUOTENAME(@name) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; ' +
                                    N'DROP DATABASE ' + QUOTENAME(@name);
                                EXEC (@sql);
                            END
                            """;
                        command.Parameters.AddWithValue("@name", name);
                        await command.ExecuteNonQueryAsync();
                    }
                }

                break;

            case DatabaseProvider.Sqlite:
                foreach (var name in names)
                {
                    foreach (var suffix in (string[])["", "-wal", "-shm", "-journal"])
                    {
                        try
                        {
                            File.Delete(IsolatedDatabases.SqlitePath(name) + suffix);
                        }
                        catch (IOException)
                        {
                            // Still open by a pooled connection; it's in the temp directory either way.
                        }
                    }
                }

                break;
        }
    }
}
