using Microsoft.Extensions.Configuration;

namespace Bitwarden.Server.Sdk.Database.Testing.Tests;

public class TestDatabasesTests
{
    [Fact]
    public void Get_NoProviders_ReturnsATargetForEveryProvider()
    {
        var targets = TestDatabases.Get(Configuration());

        Assert.Equal(Enum.GetValues<DatabaseProvider>(), targets.Select(t => t.Provider));
    }

    [Fact]
    public void Get_ReturnsRequestedProvidersOnceInOrder()
    {
        var targets = TestDatabases.Get(
            Configuration(),
            [DatabaseProvider.Sqlite, DatabaseProvider.SqlServer, DatabaseProvider.Sqlite]);

        Assert.Equal([DatabaseProvider.Sqlite, DatabaseProvider.SqlServer], targets.Select(t => t.Provider));
    }

    [Fact]
    public void Get_UnconfiguredProvider_IsSkipped()
    {
        var target = Assert.Single(TestDatabases.Get(Configuration(), [DatabaseProvider.MySql]));

        Assert.Equal("MySql is not configured", target.SkipReason);
        Assert.Equal("MySql", target.ToString());
    }

    [Fact]
    public void Get_DisabledProvider_IsSkipped()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "Sqlite"),
            ("Databases:0:Enabled", "false"));

        var target = Assert.Single(TestDatabases.Get(configuration, [DatabaseProvider.Sqlite]));

        Assert.Equal("Sqlite is disabled", target.SkipReason);
    }

    [Fact]
    public void Get_EnabledProvider_IsNotSkipped()
    {
        var configuration = Configuration(("Databases:0:Type", "PostgreSql"));

        var target = Assert.Single(TestDatabases.Get(configuration, [DatabaseProvider.PostgreSql]));

        Assert.Null(target.SkipReason);
    }

    [Fact]
    public void Get_InvalidConfiguration_Throws()
    {
        var configuration = Configuration(("Databases:0:Type", "Oracle"));

        Assert.Throws<InvalidOperationException>(() => TestDatabases.Get(configuration));
    }

    [Fact]
    public void Get_SeveralEntriesForAProvider_ReturnsATargetForEach()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "MySql"),
            ("Databases:0:ConnectionString", "Server=mysql"),
            ("Databases:1:Type", "Sqlite"),
            ("Databases:2:Type", "MySql"),
            ("Databases:2:Name", "MariaDb"),
            ("Databases:2:ConnectionString", "Server=mariadb"),
            ("Databases:2:Enabled", "false"));

        var targets = TestDatabases.Get(configuration, [DatabaseProvider.MySql, DatabaseProvider.Sqlite]);

        Assert.Equal(["MySql", "MariaDb", "Sqlite"], targets.Select(target => target.Name));
        Assert.All(targets.Take(2), target => Assert.Equal(DatabaseProvider.MySql, target.Provider));
        Assert.Equal([null, "MariaDb is disabled", null], targets.Select(target => target.SkipReason));
    }

    private static IConfiguration Configuration(params (string Key, string? Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => KeyValuePair.Create(v.Key, v.Value)))
            .Build();
}
