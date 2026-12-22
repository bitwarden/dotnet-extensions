using System.ComponentModel;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// Builds the services of a migration test snippet. Called by the <c>Create</c> helper the package
/// compiles into each snippet; not intended for direct use.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class MigrationServices
{
    /// <summary>
    /// The environment variable the migration tester sets to the provider of the database under test.
    /// </summary>
    internal const string ProviderVariable = "BW_MIGRATION_TEST_PROVIDER";

    /// <summary>
    /// The environment variable the migration tester sets to the connection string of the database
    /// under test.
    /// </summary>
    internal const string ConnectionStringVariable = "BW_MIGRATION_TEST_CONNECTION_STRING";

    /// <summary>
    /// The environment variable the migration tester sets to the file the base snippet's output is
    /// written to and the head snippet's input is read from.
    /// </summary>
    internal const string DataVariable = "BW_MIGRATION_TEST_DATA";

    /// <summary>
    /// The environment variable the migration tester sets to its working directory, which holds the
    /// snippets' <c>config.json</c>.
    /// </summary>
    internal const string WorkingDirectoryVariable = "BW_MIGRATION_TEST_WORKING_DIR";

    /// <summary>
    /// Builds an <see cref="IServiceProvider"/> holding logging, <see cref="IConfiguration"/> and,
    /// when the migration tester names one, the <see cref="TestDatabase"/> that every schema's
    /// <see cref="DatabaseOptions"/> point at. Every schema registered, found through its keyed
    /// <see cref="IDatabaseMigrator"/>, is then migrated with this snippet's code before it returns.
    /// </summary>
    /// <remarks>
    /// Configuration is loaded from an optional <c>config.json</c> in the migration tester's working
    /// directory, then from environment variables.
    /// </remarks>
    /// <param name="configureServices">Registers the snippet's own services.</param>
    /// <exception cref="InvalidOperationException">
    /// The migration tester named a database, but nothing is registered to migrate it.
    /// </exception>
    public static IServiceProvider Build(Action<IServiceCollection> configureServices)
    {
        var config = new ConfigurationBuilder()
            .SetBasePath(ConfigurationDirectory())
            .AddJsonFile("config.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        var provider = System.Environment.GetEnvironmentVariable(ProviderVariable);
        var connectionString = System.Environment.GetEnvironmentVariable(ConnectionStringVariable);
        var database = provider is not null && connectionString is not null
            ? new TestDatabase(Enum.Parse<DatabaseProvider>(provider), connectionString)
            : null;

        return Build(configureServices, database, config);
    }

    internal static IServiceProvider Build(
        Action<IServiceCollection> configureServices,
        TestDatabase? database,
        IConfiguration config)
    {
        var services = new ServiceCollection();
        // No providers, so nothing logs unless the snippet adds one.
        services.AddLogging();
        services.AddSingleton<IConfiguration>(config);

        if (database is not null)
        {
            services.AddSingleton(database);
            services.ConfigureAll<DatabaseOptions>(options =>
            {
                options.Provider = database.Provider;
                options.ConnectionString = database.ConnectionString;
            });
        }

        configureServices(services);
        var serviceProvider = services.BuildServiceProvider();

        if (database is not null)
        {
            var keys = SchemaMigrations.Keys(services);
            if (keys.Count == 0)
            {
                throw SchemaMigrations.NothingToMigrateInSnippet(database.Provider);
            }

            // Create is synchronous so a snippet can call it without await, and a snippet is a console
            // program with no synchronization context to deadlock on.
            foreach (var key in keys)
            {
                SchemaMigrations.MigrateAsync(serviceProvider, key).GetAwaiter().GetResult();
            }
        }

        return serviceProvider;
    }

    /// <summary>
    /// Writes a base snippet's output for the head snippet, to the file the migration tester names.
    /// </summary>
    /// <param name="output">The base snippet's <see cref="BaseContext.Output"/>.</param>
    /// <exception cref="InvalidOperationException">The snippet isn't being run by the migration tester.</exception>
    public static void WriteOutput(JsonObject output) => WriteOutput(output, DataPath());

    /// <summary>
    /// Reads what the base snippet wrote, from the file the migration tester names.
    /// </summary>
    /// <returns>The base snippet's output, for <see cref="HeadContext.Input"/>.</returns>
    /// <exception cref="InvalidOperationException">
    /// The snippet isn't being run by the migration tester, or the base snippet wrote nothing.
    /// </exception>
    public static JsonObject ReadInput() => ReadInput(DataPath());

    internal static void WriteOutput(JsonObject output, string path)
        => File.WriteAllText(path, output.ToJsonString());

    internal static JsonObject ReadInput(string path)
    {
        if (!File.Exists(path))
        {
            throw new InvalidOperationException(
                $"The base snippet wrote no output to {path}. It writes its output when it exits normally, after calling Create.");
        }

        return JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? [];
    }

    /// <summary>
    /// The migration tester's working directory, which it names for each snippet it runs. Without
    /// it, the parent of the snippet's directory, which is the working directory for a snippet in one
    /// of its checkouts — unless a checkout is a link, whose parent is wherever it really lives.
    /// </summary>
    internal static string ConfigurationDirectory()
        => System.Environment.GetEnvironmentVariable(WorkingDirectoryVariable)
            ?? Directory.GetParent(Directory.GetCurrentDirectory())!.FullName;

    private static string DataPath()
        => System.Environment.GetEnvironmentVariable(DataVariable)
            ?? throw new InvalidOperationException(
                $"{DataVariable} isn't set. Run snippets with migration-tester, or set it to a file path when running one by hand.");
}
