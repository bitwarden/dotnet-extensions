using Microsoft.Extensions.Configuration;

namespace Bitwarden.Server.Sdk.Database.Testing.Tests;

public class TestDatabaseConfigurationTests
{
    [Fact]
    public void GetDatabases_ReadsEachEntry()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "SqlServer"),
            ("Databases:0:ConnectionString", "Server=localhost"),
            ("Databases:1:Type", "Sqlite"),
            ("Databases:1:Enabled", "false"));

        var databases = TestDatabaseConfiguration.GetDatabases(configuration);

        Assert.Equal(
            [
                new TestDatabaseSettings(DatabaseProvider.SqlServer, true, "Server=localhost"),
                new TestDatabaseSettings(DatabaseProvider.Sqlite, false, null),
            ],
            databases);
    }

    [Fact]
    public void GetDatabases_NoSection_ReturnsEmpty()
    {
        Assert.Empty(TestDatabaseConfiguration.GetDatabases(Configuration()));
    }

    [Theory]
    [InlineData("PostgreSql")]
    [InlineData("postgresql")]
    [InlineData("Postgres")]
    public void GetDatabases_AcceptsPostgreSqlNames(string type)
    {
        var databases = TestDatabaseConfiguration.GetDatabases(Configuration(("Databases:0:Type", type)));

        Assert.Equal(DatabaseProvider.PostgreSql, Assert.Single(databases).Provider);
    }

    [Theory]
    [InlineData("Oracle")]
    [InlineData("42")]
    [InlineData("")]
    public void GetDatabases_UnknownType_Throws(string type)
    {
        var configuration = Configuration(("Databases:0:Type", type));

        var exception = Assert.Throws<InvalidOperationException>(() => TestDatabaseConfiguration.GetDatabases(configuration));
        Assert.Contains("Databases:0:Type", exception.Message);
    }

    [Fact]
    public void GetDatabases_ProviderListedTwice_Throws()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "MySql"),
            ("Databases:1:Type", "MySql"));

        var exception = Assert.Throws<InvalidOperationException>(() => TestDatabaseConfiguration.GetDatabases(configuration));
        Assert.Contains("MySql", exception.Message);
    }

    private static IConfiguration Configuration(params (string Key, string? Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => KeyValuePair.Create(v.Key, v.Value)))
            .Build();
}
