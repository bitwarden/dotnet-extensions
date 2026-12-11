using Microsoft.Extensions.Configuration;

namespace Bitwarden.Server.Sdk.Database.Testing.Tool;

/// <summary>
/// Picks the database a migration test runs against through <see cref="TestDatabases"/>, as database
/// tests do, and hands it to the processes the test starts.
/// </summary>
internal static class MigrationTestDatabase
{
    /// <summary>
    /// Reads <c>config.json</c> in <paramref name="workingDir"/>, then <c>BW_TEST_</c> environment variables.
    /// </summary>
    public static IConfiguration LoadConfiguration(string workingDir)
        => new ConfigurationBuilder()
            .SetBasePath(Path.GetFullPath(workingDir))
            .AddJsonFile("config.json", optional: true)
            .AddEnvironmentVariables(TestDatabaseConfiguration.EnvironmentPrefix)
            .Build();

    /// <summary>
    /// The enabled database named <paramref name="name"/>, or else the only enabled database for
    /// <paramref name="provider"/>, or else the only enabled database.
    /// </summary>
    public static TestDatabaseTarget Select(IConfiguration configuration, DatabaseProvider? provider, string? name)
    {
        var targets = TestDatabases.Get(configuration, provider is null ? null : [provider.Value]);

        if (name is not null)
        {
            var configured = TestDatabaseConfiguration.GetDatabases(configuration);
            var setting = configured.FirstOrDefault(database => string.Equals(database.Name, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException(
                    $"No database under Databases is named '{name}'. Use one of: {string.Join(", ", configured.Select(database => database.Name))}.");

            if (provider is not null && setting.Provider != provider)
            {
                throw new InvalidOperationException($"{setting.Name} is a {setting.Provider} database, not {provider}. Leave out --provider, or pass {setting.Provider}.");
            }

            var named = targets.Single(target => target.Name == setting.Name);
            return named.SkipReason is null
                ? named
                : throw new InvalidOperationException($"{named.SkipReason}. Enable it under Databases to run against it.");
        }

        var enabled = targets.Where(target => target.SkipReason is null).ToList();
        return enabled.Count switch
        {
            1 => enabled[0],
            0 => throw new InvalidOperationException(provider is null
                ? "No database is enabled under Databases."
                : $"No {provider} database is enabled under Databases."),
            _ => throw new InvalidOperationException(
                $"More than one database is enabled ({string.Join(", ", enabled)}); choose one with --database."),
        };
    }

    /// <summary>
    /// Names <paramref name="database"/> to a snippet, which reads it through <see cref="MigrationServices"/>.
    /// </summary>
    public static void AddTo(IDictionary<string, string?> environment, TestDatabase database)
    {
        environment[MigrationServices.ProviderVariable] = database.Provider.ToString();
        environment[MigrationServices.ConnectionStringVariable] = database.ConnectionString;
    }
}
