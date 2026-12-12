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
    /// The enabled database for <paramref name="provider"/>, or the only enabled database when no
    /// provider is named.
    /// </summary>
    public static TestDatabaseTarget Select(IConfiguration configuration, DatabaseProvider? provider)
    {
        if (provider is not null)
        {
            var target = TestDatabases.Get(configuration, [provider.Value])[0];
            return target.SkipReason is null
                ? target
                : throw new InvalidOperationException($"{provider} is not an enabled database under Databases.");
        }

        var enabled = TestDatabases.Get(configuration).Where(t => t.SkipReason is null).ToList();
        return enabled.Count switch
        {
            1 => enabled[0],
            0 => throw new InvalidOperationException("No database is enabled under Databases."),
            _ => throw new InvalidOperationException(
                $"More than one database is enabled ({string.Join(", ", enabled)}); choose one with --provider."),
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
