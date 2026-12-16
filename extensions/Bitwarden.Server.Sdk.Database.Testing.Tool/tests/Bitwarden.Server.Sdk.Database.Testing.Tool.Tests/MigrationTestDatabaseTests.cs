using Microsoft.Extensions.Configuration;

namespace Bitwarden.Server.Sdk.Database.Testing.Tool.Tests;

public class MigrationTestDatabaseTests
{
    [Fact]
    public async Task Select_OneEnabledDatabase_NeedsNoProvider()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "SqlServer"),
            ("Databases:0:Enabled", "false"),
            ("Databases:1:Type", "PostgreSql"),
            ("Databases:1:ConnectionString", "Host=localhost"));

        var target = MigrationTestDatabase.Select(configuration, provider: null, name: null);

        Assert.Equal(DatabaseProvider.PostgreSql, target.Provider);
        Assert.Equal("Host=localhost", (await target.GetDatabaseAsync()).ConnectionString);
    }

    [Fact]
    public void Select_SeveralEnabledDatabases_NeedsAProvider()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "SqlServer"),
            ("Databases:1:Type", "PostgreSql"));

        var exception = Assert.Throws<InvalidOperationException>(() => MigrationTestDatabase.Select(configuration, provider: null, name: null));
        Assert.Equal("More than one database is enabled (SqlServer, PostgreSql); choose one with --database.", exception.Message);

        Assert.Equal(DatabaseProvider.SqlServer, MigrationTestDatabase.Select(configuration, DatabaseProvider.SqlServer, name: null).Provider);
    }

    [Fact]
    public void Select_NoEnabledDatabase_Throws()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "Sqlite"),
            ("Databases:0:Enabled", "false"));

        var anyProvider = Assert.Throws<InvalidOperationException>(() => MigrationTestDatabase.Select(configuration, provider: null, name: null));
        var sqlite = Assert.Throws<InvalidOperationException>(() => MigrationTestDatabase.Select(configuration, DatabaseProvider.Sqlite, name: null));

        Assert.Equal("No database is enabled under Databases.", anyProvider.Message);
        Assert.Equal("No Sqlite database is enabled under Databases.", sqlite.Message);
    }

    [Fact]
    public void Select_ByName_PicksThatEntry()
    {
        var configuration = MySqlAndMariaDb();

        var target = MigrationTestDatabase.Select(configuration, provider: null, name: "mariadb");

        Assert.Equal("MariaDb", target.Name);
        Assert.Equal(DatabaseProvider.MySql, target.Provider);
    }

    [Fact]
    public void Select_ProviderWithSeveralEntries_NeedsAName()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => MigrationTestDatabase.Select(MySqlAndMariaDb(), DatabaseProvider.MySql, name: null));

        Assert.Equal("More than one database is enabled (MySql, MariaDb); choose one with --database.", exception.Message);
    }

    [Fact]
    public void Select_UnknownName_ListsTheNames()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => MigrationTestDatabase.Select(MySqlAndMariaDb(), provider: null, name: "Percona"));

        Assert.Equal("No database under Databases is named 'Percona'. Use one of: MySql, MariaDb.", exception.Message);
    }

    [Fact]
    public void Select_NameOfAnotherProvider_SaysWhichItIs()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => MigrationTestDatabase.Select(MySqlAndMariaDb(), DatabaseProvider.PostgreSql, name: "MariaDb"));

        Assert.Equal("MariaDb is a MySql database, not PostgreSql. Leave out --provider, or pass MySql.", exception.Message);
    }

    [Fact]
    public void Select_DisabledName_SaysSo()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "MySql"),
            ("Databases:0:Name", "MariaDb"),
            ("Databases:0:Enabled", "false"));

        var exception = Assert.Throws<InvalidOperationException>(
            () => MigrationTestDatabase.Select(configuration, provider: null, name: "MariaDb"));

        Assert.Equal("MariaDb is disabled. Enable it under Databases to run against it.", exception.Message);
    }

    [Fact]
    public async Task LoadConfiguration_ReadsConfigJsonInTheWorkingDirectory()
    {
        var workingDir = Directory.CreateTempSubdirectory("migration-tester-tests-").FullName;
        try
        {
            File.WriteAllText(
                Path.Combine(workingDir, "config.json"),
                """{ "Databases": [ { "Type": "Sqlite", "ConnectionString": "Data Source=x.db" } ] }""");

            var target = MigrationTestDatabase.Select(MigrationTestDatabase.LoadConfiguration(workingDir), provider: null, name: null);

            Assert.Equal(DatabaseProvider.Sqlite, target.Provider);
            Assert.Equal("Data Source=x.db", (await target.GetDatabaseAsync()).ConnectionString);
        }
        finally
        {
            Directory.Delete(workingDir, recursive: true);
        }
    }

    [Fact]
    public void AddTo_SetsTheVariablesSnippetsRead()
    {
        var environment = new Dictionary<string, string?>();

        MigrationTestDatabase.AddTo(environment, new TestDatabase(DatabaseProvider.PostgreSql, "Host=localhost"));

        Assert.Equal("PostgreSql", environment["BW_MIGRATION_TEST_PROVIDER"]);
        Assert.Equal("Host=localhost", environment["BW_MIGRATION_TEST_CONNECTION_STRING"]);
    }

    private static IConfiguration MySqlAndMariaDb()
        => Configuration(
            ("Databases:0:Type", "MySql"),
            ("Databases:0:ConnectionString", "Server=mysql"),
            ("Databases:1:Type", "MySql"),
            ("Databases:1:Name", "MariaDb"),
            ("Databases:1:ConnectionString", "Server=mariadb"));

    private static IConfiguration Configuration(params (string Key, string? Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => KeyValuePair.Create(v.Key, v.Value)))
            .Build();
}
