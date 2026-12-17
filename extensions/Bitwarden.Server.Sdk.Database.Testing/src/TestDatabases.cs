using System.Reflection;
using Microsoft.Extensions.Configuration;

namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// Reads which databases tests run against, from the <c>Databases</c> configuration section.
/// </summary>
/// <example>
/// <code>
/// var configuration = TestDatabases.LoadConfiguration(typeof(MyTests).Assembly);
/// foreach (var target in TestDatabases.Get(configuration))
/// {
///     if (target.SkipReason is not null)
///         continue;
///
///     await using var services = await target.CreateServicesAsync&lt;MyTestServices&gt;();
///     // ...
/// }
/// </code>
/// </example>
public static class TestDatabases
{
    /// <summary>
    /// Loads the configuration for a test assembly: its user secrets, then environment variables
    /// prefixed with <c>BW_TEST_</c>. Built once per assembly.
    /// </summary>
    /// <param name="testAssembly">The test assembly, whose <c>UserSecretsId</c> is used if it has one.</param>
    public static IConfiguration LoadConfiguration(Assembly testAssembly)
        => TestDatabaseConfiguration.ForTestAssembly(testAssembly);

    /// <summary>
    /// One target per configured entry, grouped by provider in the order given, and in configuration
    /// order within a provider. A provider with no entry gives one target, and an entry that is
    /// disabled gives a target, with a <see cref="TestDatabaseTarget.SkipReason"/>.
    /// </summary>
    /// <param name="configuration">Configuration holding a <c>Databases</c> section.</param>
    /// <param name="providers">The providers to return targets for. Defaults to all of them.</param>
    /// <exception cref="InvalidOperationException">
    /// An entry names an unknown provider, two entries share a name, or a provider has more than one
    /// enabled entry without a connection string.
    /// </exception>
    public static IReadOnlyList<TestDatabaseTarget> Get(
        IConfiguration configuration,
        IEnumerable<DatabaseProvider>? providers = null)
        => Get(configuration, providers, TestDatabaseProvisioner.GetConnectionStringAsync);

    internal static IReadOnlyList<TestDatabaseTarget> Get(
        IConfiguration configuration,
        IEnumerable<DatabaseProvider>? providers,
        Func<DatabaseProvider, Task<string>> provision)
    {
        var settings = TestDatabaseConfiguration.GetDatabases(configuration);

        return (providers ?? Enum.GetValues<DatabaseProvider>())
            .Distinct()
            .SelectMany(provider =>
            {
                var entries = settings.Where(setting => setting.Provider == provider).ToList();
                return entries.Count == 0
                    ? [new TestDatabaseTarget(provider, provider.ToString(), $"{provider} is not configured", null, configuration, provision)]
                    : entries.Select(setting => new TestDatabaseTarget(
                        provider,
                        setting.Name,
                        setting.Enabled ? null : $"{setting.Name} is disabled",
                        setting.ConnectionString,
                        configuration,
                        provision));
            })
            .ToList();
    }
}
