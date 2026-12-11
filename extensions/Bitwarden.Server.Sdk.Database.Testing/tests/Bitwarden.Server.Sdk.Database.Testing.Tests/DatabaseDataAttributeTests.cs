using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit.Sdk;

namespace Bitwarden.Server.Sdk.Database.Testing.Tests;

public class DatabaseDataAttributeTests
{
    [Fact]
    public async Task GetDataAsync_SkippedTargets_GiveLabelledSkippedRows()
    {
        var configuration = Configuration(("Databases:0:Type", "MySql"), ("Databases:0:Enabled", "false"));

        var rows = await GetDataAsync(new DatabaseDataAttribute<NoServices>(), configuration, [DatabaseProvider.SqlServer, DatabaseProvider.MySql]);

        Assert.Collection(
            rows,
            row =>
            {
                Assert.Equal("SqlServer", row.Label);
                Assert.Equal("SqlServer is not configured", row.Skip);
            },
            row =>
            {
                Assert.Equal("MySql", row.Label);
                Assert.Equal("MySql is disabled", row.Skip);
            });
    }

    [Fact]
    public async Task GetDataAsync_SeveralEntriesForAProvider_GiveARowEach()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "Sqlite"),
            ("Databases:0:ConnectionString", "Data Source=:memory:"),
            ("Databases:1:Type", "Sqlite"),
            ("Databases:1:Name", "SqliteOnDisk"),
            ("Databases:1:ConnectionString", "Data Source=disk.db"));

        var rows = await GetDataAsync(new DatabaseDataAttribute<ScopedServices>(), configuration, [DatabaseProvider.Sqlite]);

        Assert.Equal(["Sqlite", "SqliteOnDisk"], rows.Select(row => row.Label));
        Assert.Equal(
            ["Data Source=:memory:", "Data Source=disk.db"],
            rows.Select(row => Assert.IsType<TestDatabase>(row.GetData()[0]).ConnectionString));
    }

    [Fact]
    public async Task GetDataAsync_ResolvesParametersFromTheTargetsServices()
    {
        var configuration = Configuration(("Databases:0:Type", "Sqlite"), ("Databases:0:ConnectionString", "Data Source=:memory:"));

        var row = Assert.Single(await GetDataAsync(new DatabaseDataAttribute<ScopedServices>(), configuration, [DatabaseProvider.Sqlite]));

        Assert.Equal("Sqlite", row.Label);
        Assert.Null(row.Skip);
        var data = row.GetData();
        Assert.Equal(DatabaseProvider.Sqlite, Assert.IsType<TestDatabase>(data[0]).Provider);
        Assert.IsType<ScopedThing>(data[1]);
    }

    [Fact]
    public async Task GetDataAsync_Isolated_GivesTheRowItsOwnDatabase()
    {
        var configuration = Configuration(("Databases:0:Type", "Sqlite"), ("Databases:0:ConnectionString", "Data Source=:memory:"));

        var row = Assert.Single(await GetDataAsync(
            new DatabaseDataAttribute<MigratedServices> { Isolated = true },
            configuration,
            [DatabaseProvider.Sqlite]));

        var options = Assert.IsAssignableFrom<IOptionsMonitor<DatabaseOptions>>(row.GetData()[2]).Get("Shop");
        Assert.Contains("bwtest_shop_", options.ConnectionString);
    }

    [Fact]
    public async Task GetDataAsync_DisposesTheScopeAndServicesWithTheTracker()
    {
        var configuration = Configuration(("Databases:0:Type", "Sqlite"), ("Databases:0:ConnectionString", "Data Source=:memory:"));
        var disposalTracker = new DisposalTracker();

        var row = Assert.Single(await GetDataAsync(new DatabaseDataAttribute<ScopedServices>(), configuration, [DatabaseProvider.Sqlite], disposalTracker));
        var thing = Assert.IsType<ScopedThing>(row.GetData()[1]);
        Assert.False(thing.Disposed);

        await disposalTracker.DisposeAsync();

        Assert.True(thing.Disposed);
    }

    [Fact]
    public async Task GetDataAsync_OneProviderFails_OnlyItsRowCarriesTheFailure()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "Sqlite"),
            ("Databases:0:ConnectionString", "Data Source=:memory:"),
            ("Databases:1:Type", "PostgreSql"));
        var failure = new InvalidOperationException("Docker isn't running");

        var rows = (await new DatabaseDataAttribute<ScopedServices>().GetDataAsync(
            TestDatabases.Get(configuration, [DatabaseProvider.Sqlite, DatabaseProvider.PostgreSql], _ => throw failure),
            Method(nameof(SampleTest)),
            new DisposalTracker())).ToArray();

        Assert.Equal(["Sqlite", "PostgreSql"], rows.Select(r => r.Label));

        var good = rows[0];
        Assert.False(good.Traits?.ContainsKey(DatabaseDataAttribute<ScopedServices>.FailureTrait) ?? false);
        Assert.IsType<TestDatabase>(good.GetData()[0]);

        var failed = rows[1];
        Assert.Null(failed.Skip);
        Assert.Equal([null, null, null], failed.GetData());
        var thrown = Assert.Throws<InvalidOperationException>(() => DatabaseDataAttribute<ScopedServices>.ThrowIfFailed(Traits(failed)));
        Assert.Same(failure, thrown);

        // Thrown once: a rerun of the row doesn't find a stale failure.
        DatabaseDataAttribute<ScopedServices>.ThrowIfFailed(Traits(failed));
    }

    [Fact]
    public async Task GetDataAsync_FailedRow_ValueTypeParametersGetDefaults()
    {
        var configuration = Configuration(("Databases:0:Type", "MySql"));

        var row = Assert.Single(await new DatabaseDataAttribute<NoServices>().GetDataAsync(
            TestDatabases.Get(configuration, [DatabaseProvider.MySql], _ => throw new InvalidOperationException()),
            Method(nameof(ValueTypeTest)),
            new DisposalTracker()));

        Assert.Equal([0, null, false], row.GetData());
    }

    [Fact]
    public void ThrowIfFailed_RowWithoutAFailure_DoesNothing()
    {
        DatabaseDataAttribute<NoServices>.ThrowIfFailed(new Dictionary<string, IReadOnlyCollection<string>>());
        DatabaseDataAttribute<NoServices>.ThrowIfFailed(new Dictionary<string, IReadOnlyCollection<string>>
        {
            [DatabaseDataAttribute<NoServices>.FailureTrait] = ["unknown"],
        });
    }

    [Fact]
    public async Task GetData_NothingConfigured_SkipsEveryProvider()
    {
        // Reads the real configuration, so only meaningful where no BW_TEST_ databases are set.
        Assert.SkipWhen(
            System.Environment.GetEnvironmentVariables().Keys.Cast<string>().Any(k => k.StartsWith("BW_TEST_", StringComparison.Ordinal)),
            "BW_TEST_ variables are set");

        var rows = await new DatabaseDataAttribute<NoServices>().GetData(Method(nameof(NoParameters)), new DisposalTracker());

        Assert.Equal(Enum.GetNames<DatabaseProvider>(), rows.Select(r => r.Label));
        Assert.All(rows, row => Assert.NotNull(row.Skip));
    }

    [Fact]
    public void SupportsDiscoveryEnumeration_IsFalse()
    {
        Assert.False(new DatabaseDataAttribute<NoServices>().SupportsDiscoveryEnumeration());
    }

    private static ValueTask<IReadOnlyCollection<ITheoryDataRow>> GetDataAsync<TServices>(
        DatabaseDataAttribute<TServices> attribute,
        IConfiguration configuration,
        DatabaseProvider[] providers,
        DisposalTracker? disposalTracker = null)
        where TServices : IDatabaseTestServices
        => attribute.GetDataAsync(
            TestDatabases.Get(configuration, providers, _ => throw new InvalidOperationException("Unexpected provisioning.")),
            Method(nameof(SampleTest)),
            disposalTracker ?? new DisposalTracker());

    private static MethodInfo Method(string name)
        => typeof(DatabaseDataAttributeTests).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;

    private static void SampleTest(TestDatabase database, ScopedThing thing, IOptionsMonitor<DatabaseOptions> options)
    {
    }

    private static void NoParameters()
    {
    }

    private static void ValueTypeTest(int count, string? name, bool flag)
    {
    }

    private static IReadOnlyDictionary<string, IReadOnlyCollection<string>> Traits(ITheoryDataRow row)
        => row.Traits!.ToDictionary(t => t.Key, t => (IReadOnlyCollection<string>)t.Value);

    private static IConfiguration Configuration(params (string Key, string? Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => KeyValuePair.Create(v.Key, v.Value)))
            .Build();

    private sealed class NoServices : IDatabaseTestServices
    {
        public static void ConfigureServices(DatabaseTestContext context)
        {
        }
    }

    private sealed class ScopedServices : IDatabaseTestServices
    {
        public static void ConfigureServices(DatabaseTestContext context) => context.Services.AddScoped<ScopedThing>();
    }

    private sealed class MigratedServices : IDatabaseTestServices
    {
        public static void ConfigureServices(DatabaseTestContext context)
        {
            ScopedServices.ConfigureServices(context);
            context.Services.AddKeyedScoped<IDatabaseMigrator>("Shop", (_, _) => new NoOpMigrator());
        }
    }

    private sealed class NoOpMigrator : IDatabaseMigrator
    {
        public string Name => "Shop";

        public Task MigrateAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class ScopedThing : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }
}
