using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.Extensions.Configuration;

namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// Reads which databases tests run against.
/// </summary>
internal static class TestDatabaseConfiguration
{
    internal const string EnvironmentPrefix = "BW_TEST_";

    private static readonly ConcurrentDictionary<Assembly, IConfiguration> s_configurations = new();

    /// <summary>
    /// The configuration for a test assembly: its user secrets, then <c>BW_TEST_</c> environment
    /// variables. Built once per assembly.
    /// </summary>
    public static IConfiguration ForTestAssembly(Assembly assembly)
        => s_configurations.GetOrAdd(assembly, static assembly => new ConfigurationBuilder()
            .AddUserSecrets(assembly, optional: true, reloadOnChange: false)
            .AddEnvironmentVariables(EnvironmentPrefix)
            .Build());

    /// <summary>
    /// The entries under <c>Databases</c>, at most one per provider.
    /// </summary>
    public static IReadOnlyList<TestDatabaseSettings> GetDatabases(IConfiguration configuration)
    {
        var databases = new List<TestDatabaseSettings>();

        foreach (var section in configuration.GetSection("Databases").GetChildren())
        {
            var type = section["Type"];
            if (!TryParseProvider(type, out var provider))
            {
                throw new InvalidOperationException(
                    $"Databases:{section.Key}:Type is '{type}', which is not a database provider. " +
                    $"Use one of: {string.Join(", ", Enum.GetNames<DatabaseProvider>())}.");
            }

            if (databases.Exists(d => d.Provider == provider))
            {
                throw new InvalidOperationException($"{provider} is configured more than once under Databases.");
            }

            databases.Add(new TestDatabaseSettings(
                provider,
                section.GetValue("Enabled", defaultValue: true),
                section["ConnectionString"]));
        }

        return databases;
    }

    private static bool TryParseProvider(string? value, out DatabaseProvider provider)
    {
        // The server's test configuration names PostgreSQL "Postgres".
        if (string.Equals(value, "Postgres", StringComparison.OrdinalIgnoreCase))
        {
            provider = DatabaseProvider.PostgreSql;
            return true;
        }

        return Enum.TryParse(value, ignoreCase: true, out provider) && Enum.IsDefined(provider);
    }
}
