using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// A database provider tests may run against, as configured under <c>Databases</c>. Returned by
/// <see cref="TestDatabases.Get(Microsoft.Extensions.Configuration.IConfiguration, IEnumerable{DatabaseProvider})"/>.
/// </summary>
/// <remarks>
/// A provider that is enabled with no connection string gets a database of its own the first time
/// it's asked for — a container for SQL Server, PostgreSQL and MySQL, a temporary file for SQLite —
/// shared for the rest of the process.
/// </remarks>
public sealed class TestDatabaseTarget
{
    // Keyed by connection string and migrator key, so each schema is migrated once per database.
    private static readonly ConcurrentDictionary<(string ConnectionString, object Key), Lazy<Task>> s_migrations = new();

    private readonly string? _connectionString;
    private readonly IConfiguration _configuration;
    private readonly Func<DatabaseProvider, Task<string>> _provision;

    internal TestDatabaseTarget(
        DatabaseProvider provider,
        string name,
        string? skipReason,
        string? connectionString,
        IConfiguration configuration,
        Func<DatabaseProvider, Task<string>> provision)
    {
        Provider = provider;
        Name = name;
        SkipReason = skipReason;
        _connectionString = connectionString;
        _configuration = configuration;
        _provision = provision;
    }

    /// <summary>
    /// The database engine.
    /// </summary>
    public DatabaseProvider Provider { get; }

    /// <summary>
    /// The configuration entry's <c>Name</c>, or the provider's name when it has none. Distinct among
    /// the targets <see cref="TestDatabases.Get(Microsoft.Extensions.Configuration.IConfiguration, IEnumerable{DatabaseProvider})"/> returns.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Why tests shouldn't run against this database, or <see langword="null"/> when they can.
    /// </summary>
    public string? SkipReason { get; }

    /// <summary>
    /// Whether the database is created for the tests rather than configured, which also means its
    /// credentials are throwaway defaults.
    /// </summary>
    internal bool CreatedForTests => string.IsNullOrEmpty(_connectionString);

    /// <summary>
    /// The configured database, or the one created for this provider when it has no connection string.
    /// </summary>
    /// <exception cref="InvalidOperationException">The target has a <see cref="SkipReason"/>.</exception>
    public async Task<TestDatabase> GetDatabaseAsync()
    {
        if (SkipReason is not null)
        {
            throw new InvalidOperationException(SkipReason);
        }

        return new TestDatabase(Provider, CreatedForTests ? await _provision(Provider) : _connectionString!, Name);
    }

    /// <summary>
    /// Builds services against this database with <see cref="IDatabaseTestServices.ConfigureServices"/>.
    /// </summary>
    /// <typeparam name="TServices">Registers the schema and anything else the tests resolve.</typeparam>
    /// <param name="isolated">
    /// Whether to give each schema a new database of its own instead of sharing this one.
    /// </param>
    /// <inheritdoc cref="CreateServicesAsync(Action{DatabaseTestContext}, bool)" />
    public Task<ServiceProvider> CreateServicesAsync<TServices>(bool isolated = false)
        where TServices : IDatabaseTestServices
        => CreateServicesAsync(TServices.ConfigureServices, isolated);

    /// <summary>
    /// Builds services against this database.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Before <paramref name="configureServices"/> runs, the services hold logging with no providers,
    /// the test <see cref="IConfiguration"/>, the <see cref="TestDatabase"/>, and
    /// <see cref="DatabaseOptions"/> for every name.
    /// </para>
    /// <para>
    /// By default every name points at this database. When the database
    /// was created for the tests, every schema registered — found through its keyed
    /// <see cref="IDatabaseMigrator"/> — is migrated before this returns, once per database for the
    /// process. A configured database is never migrated.
    /// </para>
    /// <para>
    /// When <paramref name="isolated"/> is <see langword="true"/>, each name points at a new database of its own on
    /// this database's server, migrates every schema registered into it before this returns, and drops
    /// it, through the schema's <see cref="DbContext"/>, when the services are disposed.
    /// </para>
    /// </remarks>
    /// <param name="configureServices">Registers the schema and anything else the tests resolve.</param>
    /// <param name="isolated">
    /// Whether to give each schema a new database of its own instead of sharing this one.
    /// </param>
    /// <returns>The services, which the caller disposes.</returns>
    /// <exception cref="InvalidOperationException">
    /// The target has a <see cref="SkipReason"/>, or the database was created for the tests, or is
    /// isolated, and nothing is registered to migrate it.
    /// </exception>
    public async Task<ServiceProvider> CreateServicesAsync(
        Action<DatabaseTestContext> configureServices,
        bool isolated = false)
    {
        var database = await GetDatabaseAsync();
        var isolatedDatabases = isolated ? new IsolatedDatabases(database) : null;

        // Code that builds its connections from TestDatabase rather than DatabaseOptions is isolated too.
        var testDatabase = isolatedDatabases?.Database ?? database;

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_configuration);
        services.AddSingleton(testDatabase);
        if (isolatedDatabases is not null)
        {
            services.AddSingleton<IConfigureOptions<DatabaseOptions>>(isolatedDatabases);
        }
        else
        {
            services.ConfigureAll<DatabaseOptions>(options =>
            {
                options.Provider = database.Provider;
                options.ConnectionString = database.ConnectionString;
            });
        }

        configureServices(new DatabaseTestContext
        {
            Database = testDatabase,
            Configuration = _configuration,
            Services = services,
        });

        var migratorKeys = SchemaMigrations.Keys(services);
        if ((isolatedDatabases is not null || CreatedForTests) && migratorKeys.Count == 0)
        {
            throw SchemaMigrations.NothingToMigrateForTests(Provider);
        }

        if (isolatedDatabases is not null)
        {
            var registrations = services.ToArray();
            services.AddSingleton(_ => new IsolatedDatabaseCleanup(registrations, isolatedDatabases));
        }

        var serviceProvider = services.BuildServiceProvider();
        try
        {
            if (isolatedDatabases is not null)
            {
                // Resolved first so it's disposed last, after everything that might hold a connection.
                serviceProvider.GetRequiredService<IsolatedDatabaseCleanup>();
                await MigrateAsync(migratorKeys, serviceProvider, cacheKey: null);
            }
            else if (CreatedForTests)
            {
                await MigrateAsync(migratorKeys, serviceProvider, cacheKey: database.ConnectionString);
            }
        }
        catch
        {
            try
            {
                await serviceProvider.DisposeAsync();
            }
            catch
            {
                // Dropping a database that didn't migrate can fail too; the migration failure is
                // the one to report.
            }

            throw;
        }

        return serviceProvider;
    }

    /// <inheritdoc />
    public override string ToString() => Name;

    /// <summary>
    /// Migrates each schema in <paramref name="keys"/>. With a <paramref name="cacheKey"/>, each schema
    /// is migrated once per key for the process.
    /// </summary>
    /// <remarks>
    /// One schema at a time: schemas sharing a database share its migrations history table, and
    /// SQLite allows one writer.
    /// </remarks>
    private static async Task MigrateAsync(IReadOnlyList<object> keys, IServiceProvider serviceProvider, string? cacheKey)
    {
        foreach (var key in keys)
        {
            if (cacheKey is null)
            {
                await SchemaMigrations.MigrateAsync(serviceProvider, key);
                continue;
            }

            var migration = s_migrations.GetOrAdd(
                (cacheKey, key),
                new Lazy<Task>(() => SchemaMigrations.MigrateAsync(serviceProvider, key)));
            await migration.Value;
        }
    }
}
