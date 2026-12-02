namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// The database a test runs against. Registered as a singleton in the test's services, and every
/// schema's <see cref="DatabaseOptions"/> point at it.
/// </summary>
public sealed class TestDatabase
{
    /// <summary>
    /// Creates a description of a test database.
    /// </summary>
    /// <param name="provider">The database engine.</param>
    /// <param name="connectionString">The connection string for the database.</param>
    public TestDatabase(DatabaseProvider provider, string connectionString)
    {
        Provider = provider;
        ConnectionString = connectionString;
    }

    /// <summary>
    /// The database engine.
    /// </summary>
    public DatabaseProvider Provider { get; }

    /// <summary>
    /// The connection string for the database. One created for the tests always names a database. For
    /// isolated services this is a database of their own on the shared database's server, and each
    /// schema's <see cref="DatabaseOptions"/> names another.
    /// </summary>
    public string ConnectionString { get; }

    /// <inheritdoc />
    public override string ToString() => Provider.ToString();
}
