using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Database.Testing.Tests;

public class MigrationServicesTests
{
    [Fact]
    public void ReadInput_ReturnsWhatWriteOutputWrote()
    {
        var path = Path.Combine(Path.GetTempPath(), $"migration-test-data-{Guid.NewGuid():N}.json");
        try
        {
            MigrationServices.WriteOutput(new JsonObject { ["orderId"] = 42, ["name"] = "widget" }, path);

            var input = MigrationServices.ReadInput(path);

            Assert.Equal(42, input["orderId"]!.GetValue<int>());
            Assert.Equal("widget", input["name"]!.GetValue<string>());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ReadInput_NoFile_SaysTheBaseWroteNothing()
    {
        var path = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.json");

        var exception = Assert.Throws<InvalidOperationException>(() => MigrationServices.ReadInput(path));

        Assert.Contains("base snippet wrote no output", exception.Message);
    }

    [Fact]
    public void ConfigurationDirectory_IsTheOneTheMigrationTesterNames()
    {
        var previous = System.Environment.GetEnvironmentVariable(MigrationServices.WorkingDirectoryVariable);
        try
        {
            System.Environment.SetEnvironmentVariable(MigrationServices.WorkingDirectoryVariable, "/work/dir");

            Assert.Equal("/work/dir", MigrationServices.ConfigurationDirectory());

            System.Environment.SetEnvironmentVariable(MigrationServices.WorkingDirectoryVariable, null);

            Assert.Equal(Directory.GetParent(Directory.GetCurrentDirectory())!.FullName, MigrationServices.ConfigurationDirectory());
        }
        finally
        {
            System.Environment.SetEnvironmentVariable(MigrationServices.WorkingDirectoryVariable, previous);
        }
    }

    [Fact]
    public void Build_WithADatabase_MigratesEverySchemaBeforeReturning()
    {
        var migrated = new List<string>();

        var services = MigrationServices.Build(
            s =>
            {
                s.AddKeyedScoped<IDatabaseMigrator>("Orders", (_, _) => new RecordingMigrator("Orders", migrated));
                s.AddKeyedScoped<IDatabaseMigrator>("Invoices", (_, _) => new RecordingMigrator("Invoices", migrated));
            },
            new TestDatabase(DatabaseProvider.Sqlite, "Data Source=snippet.db"),
            new ConfigurationBuilder().Build());

        Assert.Equal(["Orders", "Invoices"], migrated);
        Assert.Equal("Data Source=snippet.db", services.GetRequiredService<TestDatabase>().ConnectionString);
        Assert.Equal("Data Source=snippet.db", services.GetRequiredService<IOptionsMonitor<DatabaseOptions>>().Get("Orders").ConnectionString);
    }

    [Fact]
    public void Build_WithADatabaseAndNothingToMigrateIt_Throws()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => MigrationServices.Build(
            _ => { },
            new TestDatabase(DatabaseProvider.MySql, "Server=db"),
            new ConfigurationBuilder().Build()));

        Assert.Equal(
            "The snippet registered nothing to migrate the MySql database, and each snippet migrates it with its " +
            "own code. Register a keyed IDatabaseMigrator for each schema in Create, as Add{Schema}() does.",
            exception.Message);
    }

    [Fact]
    public void Build_WithoutADatabase_MigratesNothing()
    {
        var migrated = new List<string>();

        var services = MigrationServices.Build(
            s => s.AddKeyedScoped<IDatabaseMigrator>("Orders", (_, _) => new RecordingMigrator("Orders", migrated)),
            database: null,
            new ConfigurationBuilder().Build());

        Assert.Empty(migrated);
        Assert.Null(services.GetService<TestDatabase>());
    }

    private sealed class RecordingMigrator : IDatabaseMigrator
    {
        private readonly List<string> _migrated;

        public RecordingMigrator(string name, List<string> migrated)
        {
            Name = name;
            _migrated = migrated;
        }

        public string Name { get; }

        public Task MigrateAsync(CancellationToken cancellationToken = default)
        {
            _migrated.Add(Name);
            return Task.CompletedTask;
        }
    }
}
