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

        var target = MigrationTestDatabase.Select(configuration, provider: null);

        Assert.Equal(DatabaseProvider.PostgreSql, target.Provider);
        Assert.Equal("Host=localhost", (await target.GetDatabaseAsync()).ConnectionString);
    }

    [Fact]
    public void Select_SeveralEnabledDatabases_NeedsAProvider()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "SqlServer"),
            ("Databases:1:Type", "PostgreSql"));

        var exception = Assert.Throws<InvalidOperationException>(() => MigrationTestDatabase.Select(configuration, provider: null));
        Assert.Contains("--provider", exception.Message);

        Assert.Equal(DatabaseProvider.SqlServer, MigrationTestDatabase.Select(configuration, DatabaseProvider.SqlServer).Provider);
    }

    [Fact]
    public void Select_NoEnabledDatabase_Throws()
    {
        var configuration = Configuration(
            ("Databases:0:Type", "Sqlite"),
            ("Databases:0:Enabled", "false"));

        Assert.Throws<InvalidOperationException>(() => MigrationTestDatabase.Select(configuration, provider: null));
        Assert.Throws<InvalidOperationException>(() => MigrationTestDatabase.Select(configuration, DatabaseProvider.Sqlite));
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

            var target = MigrationTestDatabase.Select(MigrationTestDatabase.LoadConfiguration(workingDir), provider: null);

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

    private static IConfiguration Configuration(params (string Key, string? Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => KeyValuePair.Create(v.Key, v.Value)))
            .Build();
}
