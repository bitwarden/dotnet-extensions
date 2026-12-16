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
                new TestDatabaseSettings(DatabaseProvider.SqlServer, "SqlServer", true, "Server=localhost"),
                new TestDatabaseSettings(DatabaseProvider.Sqlite, "Sqlite", false, null),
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
    public void GetDatabases_ProviderListedTwiceWithoutNames_Throws()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "MySql"),
            ("Databases:0:ConnectionString", "Server=mysql"),
            ("Databases:1:Type", "MySql"),
            ("Databases:1:ConnectionString", "Server=mariadb"));

        var exception = Assert.Throws<InvalidOperationException>(() => TestDatabaseConfiguration.GetDatabases(configuration));

        Assert.Equal("MySql is configured more than once under Databases. Give each MySql entry a distinct Name.", exception.Message);
    }

    [Fact]
    public void GetDatabases_ProviderListedTwiceWithDistinctNames_ReadsBoth()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "MySql"),
            ("Databases:0:ConnectionString", "Server=mysql"),
            ("Databases:1:Type", "MySql"),
            ("Databases:1:Name", "MariaDb"),
            ("Databases:1:ConnectionString", "Server=mariadb"));

        var databases = TestDatabaseConfiguration.GetDatabases(configuration);

        Assert.Equal(
            [
                new TestDatabaseSettings(DatabaseProvider.MySql, "MySql", true, "Server=mysql"),
                new TestDatabaseSettings(DatabaseProvider.MySql, "MariaDb", true, "Server=mariadb"),
            ],
            databases);
    }

    [Fact]
    public void GetDatabases_NameAlreadyUsed_Throws()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "PostgreSql"),
            ("Databases:0:Name", "Primary"),
            ("Databases:1:Type", "Sqlite"),
            ("Databases:1:Name", "primary"));

        var exception = Assert.Throws<InvalidOperationException>(() => TestDatabaseConfiguration.GetDatabases(configuration));

        Assert.Equal("Databases:1:Name 'primary' is already used by another entry. Give each entry a distinct Name.", exception.Message);
    }

    [Fact]
    public void GetDatabases_NameOfAnotherProvider_Throws()
    {
        // Another provider's name would clash with the skipped target that provider gets when it has no entry.
        var configuration = Configuration(
            ("Databases:0:Type", "MySql"),
            ("Databases:0:Name", "postgresql"));

        var exception = Assert.Throws<InvalidOperationException>(() => TestDatabaseConfiguration.GetDatabases(configuration));

        Assert.Equal(
            "Databases:0:Name 'postgresql' is the name of another provider. Name the MySql entry something other than Sqlite, SqlServer or PostgreSql.",
            exception.Message);
    }

    [Fact]
    public void GetDatabases_NameOfItsOwnProvider_IsAllowed()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "MySql"),
            ("Databases:0:Name", "MySql"));

        Assert.Equal("MySql", Assert.Single(TestDatabaseConfiguration.GetDatabases(configuration)).Name);
    }

    [Fact]
    public void GetDatabases_EmptyName_Throws()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "Sqlite"),
            ("Databases:0:Name", " "));

        var exception = Assert.Throws<InvalidOperationException>(() => TestDatabaseConfiguration.GetDatabases(configuration));

        Assert.Equal("Databases:0:Name is empty. Give the entry a name, or leave Name out to use its provider's name.", exception.Message);
    }

    [Fact]
    public void GetDatabases_TwoEntriesToCreateForOneProvider_Throws()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "MySql"),
            ("Databases:1:Type", "MySql"),
            ("Databases:1:Name", "MariaDb"));

        var exception = Assert.Throws<InvalidOperationException>(() => TestDatabaseConfiguration.GetDatabases(configuration));

        Assert.Equal(
            "MySql has more than one enabled entry without a ConnectionString (MySql, MariaDb), but one created database " +
            "is shared by every MySql entry. Give all but one of them a ConnectionString.",
            exception.Message);
    }

    [Fact]
    public void GetDatabases_OneEntryToCreateAndOneConfigured_ReadsBoth()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "MySql"),
            ("Databases:1:Type", "MySql"),
            ("Databases:1:Name", "MariaDb"),
            ("Databases:1:ConnectionString", "Server=mariadb"),
            ("Databases:2:Type", "MySql"),
            ("Databases:2:Name", "Disabled"),
            ("Databases:2:Enabled", "false"));

        Assert.Equal(3, TestDatabaseConfiguration.GetDatabases(configuration).Count);
    }

    private static IConfiguration Configuration(params (string Key, string? Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => KeyValuePair.Create(v.Key, v.Value)))
            .Build();
}
