using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Database.Testing.Tests;

public class IsolatedDatabasesTests
{
    [Fact]
    public void Configure_GivesEachSchemaItsOwnDatabase()
    {
        var databases = new IsolatedDatabases(new TestDatabase(DatabaseProvider.PostgreSql, "Host=db;Database=postgres;Username=u"));

        var orders = Configure(databases, "Orders");
        var invoices = Configure(databases, "Invoices");

        Assert.Equal(DatabaseProvider.PostgreSql, orders.Provider);
        Assert.Matches("(?i)^host=db;database=bwtest_orders_[0-9a-f]{12};username=u$", orders.ConnectionString);
        Assert.Matches("(?i)^host=db;database=bwtest_invoices_[0-9a-f]{12};username=u$", invoices.ConnectionString);
        // The two schemas' databases, and the isolated TestDatabase's.
        Assert.Equal(3, databases.DatabaseNames.Count);
    }

    [Fact]
    public void Configure_SameSchema_SameDatabase()
    {
        var databases = new IsolatedDatabases(new TestDatabase(DatabaseProvider.MySql, "Server=db;Database=test"));

        Assert.Equal(Configure(databases, "Orders").ConnectionString, Configure(databases, "Orders").ConnectionString);
        Assert.Equal(2, databases.DatabaseNames.Count);
    }

    [Fact]
    public void Configure_EachInstanceGetsNewDatabases()
    {
        var database = new TestDatabase(DatabaseProvider.MySql, "Server=db");

        Assert.NotEqual(
            Configure(new IsolatedDatabases(database), "Orders").ConnectionString,
            Configure(new IsolatedDatabases(database), "Orders").ConnectionString);
    }

    [Fact]
    public void Configure_SqlServer_SetsTheInitialCatalog()
    {
        var databases = new IsolatedDatabases(new TestDatabase(DatabaseProvider.SqlServer, "Server=db;User Id=sa;TrustServerCertificate=true"));

        var builder = new SqlConnectionStringBuilder(Configure(databases, "Vault").ConnectionString);

        Assert.Matches("^bwtest_vault_[0-9a-f]{12}$", builder.InitialCatalog);
        Assert.Equal("db", builder.DataSource);
        Assert.Equal("sa", builder.UserID);
    }

    [Fact]
    public void Configure_Sqlite_UsesANewTemporaryFile()
    {
        var databases = new IsolatedDatabases(new TestDatabase(DatabaseProvider.Sqlite, "Data Source=shared.db"));

        var options = Configure(databases, "Vault");

        Assert.StartsWith($"data source={Path.GetTempPath()}bwtest_vault_", options.ConnectionString, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(".db", options.ConnectionString);
    }

    [Fact]
    public void Configure_NamesAreSafeAndShortEnoughForEveryProvider()
    {
        var databases = new IsolatedDatabases(new TestDatabase(DatabaseProvider.PostgreSql, "Host=db"));

        var weird = Configure(databases, "My-Schema.Name");
        var unnamed = Configure(databases, Options.DefaultName);
        var longName = Configure(databases, new string('x', 200));

        Assert.Contains("database=bwtest_my_schema_name_", weird.ConnectionString, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("database=bwtest_default_", unnamed.ConnectionString, StringComparison.OrdinalIgnoreCase);
        Assert.All(databases.DatabaseNames, name => Assert.InRange(name.Length, 1, 63));
        Assert.Matches("(?i)database=bwtest_x+_[0-9a-f]{12}$", longName.ConnectionString);
    }

    [Fact]
    public void Database_IsAnIsolatedDatabaseOnTheSameServer()
    {
        var databases = new IsolatedDatabases(new TestDatabase(DatabaseProvider.PostgreSql, "Host=db;Database=postgres;Username=u"));

        Assert.Equal(DatabaseProvider.PostgreSql, databases.Database.Provider);
        Assert.Matches("(?i)^host=db;database=bwtest_[0-9a-f]{12};username=u$", databases.Database.ConnectionString);
        Assert.Contains(databases.DatabaseNames, name => databases.Database.ConnectionString.Contains(name));
        Assert.DoesNotContain(Configure(databases, "Orders").ConnectionString, databases.Database.ConnectionString);
    }

    private static DatabaseOptions Configure(IsolatedDatabases databases, string name)
    {
        var options = new DatabaseOptions();
        databases.Configure(name, options);
        return options;
    }
}
