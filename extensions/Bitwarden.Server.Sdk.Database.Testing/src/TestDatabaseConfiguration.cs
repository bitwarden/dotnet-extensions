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
    /// The entries under <c>Databases</c>. A provider may have several, each with a distinct name, but at
    /// most one of a provider's enabled entries may leave out its connection string, because the
    /// database created for it is shared by the whole provider.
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

            var configuredName = section["Name"];
            if (configuredName is not null && string.IsNullOrWhiteSpace(configuredName))
            {
                throw new InvalidOperationException(
                    $"Databases:{section.Key}:Name is empty. Give the entry a name, or leave Name out to use its provider's name.");
            }

            var otherProviders = Enum.GetNames<DatabaseProvider>().Where(providerName => providerName != provider.ToString()).ToList();
            if (configuredName is not null && otherProviders.Contains(configuredName, StringComparer.OrdinalIgnoreCase))
            {
                // A provider with no entry still gets a skipped target under its own name.
                throw new InvalidOperationException(
                    $"Databases:{section.Key}:Name '{configuredName}' is the name of another provider. Name the {provider} entry " +
                    $"something other than {string.Join(", ", otherProviders[..^1])} or {otherProviders[^1]}.");
            }

            var name = configuredName ?? provider.ToString();
            if (databases.Exists(database => string.Equals(database.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(configuredName is null
                    ? $"{provider} is configured more than once under Databases. Give each {provider} entry a distinct Name."
                    : $"Databases:{section.Key}:Name '{name}' is already used by another entry. Give each entry a distinct Name.");
            }

            databases.Add(new TestDatabaseSettings(
                provider,
                name,
                section.GetValue("Enabled", defaultValue: true),
                section["ConnectionString"]));
        }

        foreach (var provider in Enum.GetValues<DatabaseProvider>())
        {
            var created = databases
                .Where(database => database.Provider == provider && database.Enabled && string.IsNullOrEmpty(database.ConnectionString))
                .Select(database => database.Name)
                .ToList();

            if (created.Count > 1)
            {
                throw new InvalidOperationException(
                    $"{provider} has more than one enabled entry without a ConnectionString ({string.Join(", ", created)}), " +
                    $"but one created database is shared by every {provider} entry. Give all but one of them a ConnectionString.");
            }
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
