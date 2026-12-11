using System.Collections.Concurrent;
using System.Data.Common;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// Points each schema at a database of its own on the test database's server, named after the
/// schema and an identifier unique to this set of services, and gives the services an isolated
/// <see cref="TestDatabase"/> of their own for code that builds its connections from that instead.
/// </summary>
internal sealed class IsolatedDatabases : IConfigureNamedOptions<DatabaseOptions>
{
    // Postgres truncates identifiers past 63 bytes; MySQL rejects names past 64.
    private const int MaxNameLength = 63;

    private readonly TestDatabase _database;
    private readonly string _id = Guid.NewGuid().ToString("N")[..12];
    private readonly ConcurrentDictionary<string, string> _databaseNames = new();

    public IsolatedDatabases(TestDatabase database)
    {
        _database = database;
        Database = new TestDatabase(database.Provider, WithDatabase(database, TestDatabaseName), database.Name);
    }

    /// <summary>
    /// The shared database whose server the isolated databases are created on.
    /// </summary>
    public TestDatabase Server => _database;

    /// <summary>
    /// The isolated database for code that reads <see cref="TestDatabase"/> rather than
    /// <see cref="DatabaseOptions"/>.
    /// </summary>
    public TestDatabase Database { get; }

    private string TestDatabaseName => $"bwtest_{_id}";

    /// <summary>
    /// The names of the databases handed out so far, the isolated <see cref="Database"/> included.
    /// </summary>
    public IReadOnlyList<string> DatabaseNames => [TestDatabaseName, .. _databaseNames.Values];

    public void Configure(string? name, DatabaseOptions options)
    {
        var databaseName = _databaseNames.GetOrAdd(name ?? Options.DefaultName, DatabaseName);

        options.Provider = _database.Provider;
        options.ConnectionString = WithDatabase(_database, databaseName);
    }

    public void Configure(DatabaseOptions options) => Configure(Options.DefaultName, options);

    private string DatabaseName(string schema)
    {
        var sanitized = new StringBuilder();
        foreach (var c in schema.ToLowerInvariant())
        {
            sanitized.Append(char.IsAsciiLetterOrDigit(c) ? c : '_');
        }

        var prefix = $"bwtest_{(sanitized.Length == 0 ? "default" : sanitized.ToString())}";
        return $"{prefix[..Math.Min(prefix.Length, MaxNameLength - _id.Length - 1)]}_{_id}";
    }

    /// <summary>
    /// The file an isolated SQLite database lives in.
    /// </summary>
    internal static string SqlitePath(string databaseName) => Path.Combine(Path.GetTempPath(), $"{databaseName}.db");

    private static string WithDatabase(TestDatabase database, string databaseName)
    {
        if (database.Provider == DatabaseProvider.SqlServer)
        {
            return new SqlConnectionStringBuilder(database.ConnectionString) { InitialCatalog = databaseName }.ConnectionString;
        }

        var builder = new DbConnectionStringBuilder { ConnectionString = database.ConnectionString };
        if (database.Provider == DatabaseProvider.Sqlite)
        {
            builder.Remove("DataSource");
            builder.Remove("Filename");
            builder["Data Source"] = SqlitePath(databaseName);
        }
        else
        {
            builder.Remove("DB");
            builder.Remove("Initial Catalog");
            builder["Database"] = databaseName;
        }

        return builder.ConnectionString;
    }
}
