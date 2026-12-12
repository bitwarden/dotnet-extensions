namespace Bitwarden.Server.Sdk.Database.Testing.Tool.Tests;

public class ConnectionStringRedactorTests
{
    [Fact]
    public void Redact_ReplacesTheWholeConnectionString()
    {
        const string connectionString = "Host=db;Username=app;Password=hunter2secret";

        var redacted = ConnectionStringRedactor.Redact($"Couldn't connect with '{connectionString}'.", connectionString, includePassword: true);

        Assert.Equal("Couldn't connect with '***'.", redacted);
    }

    [Fact]
    public void Redact_ReplacesThePasswordWhereverItAppearsAlone()
    {
        // A driver's error may echo its own rewrite of the connection string rather than the original.
        var redacted = ConnectionStringRedactor.Redact(
            "Login failed: host=db;username=app;password=hunter2secret",
            "Host=db;Username=app;Password=hunter2secret", includePassword: true);

        Assert.Equal("Login failed: host=db;username=app;password=***", redacted);
    }

    [Fact]
    public void Redact_ReplacesAPwdValue()
    {
        var redacted = ConnectionStringRedactor.Redact(
            "Access denied for root using s3cret-pw",
            "Server=db;Uid=root;Pwd=s3cret-pw", includePassword: true);

        Assert.Equal("Access denied for root using ***", redacted);
    }

    [Fact]
    public void Redact_NoPassword_LeavesOtherTextAlone()
    {
        var redacted = ConnectionStringRedactor.Redact("Opened Data Source=/tmp/x.db and app.db", "Data Source=/tmp/x.db", includePassword: true);

        Assert.Equal("Opened *** and app.db", redacted);
    }

    [Fact]
    public void Redact_UnparseableConnectionString_StillReplacesItWhole()
    {
        var redacted = ConnectionStringRedactor.Redact("Bad value: not=;=valid", "not=;=valid", includePassword: true);

        Assert.Equal("Bad value: ***", redacted);
    }

    [Fact]
    public void Redact_EmptyText_ReturnsIt()
    {
        Assert.Equal("", ConnectionStringRedactor.Redact("", "Password=x", includePassword: true));
    }

    [Fact]
    public void Redact_CreatedDatabase_LeavesItsDefaultPasswordAlone()
    {
        const string connectionString = "Host=127.0.0.1;Port=55432;Database=postgres;Username=postgres;Password=postgres";

        var redacted = ConnectionStringRedactor.Redact(
            $"Npgsql connected to postgres in /tmp/migration-tester-x; used {connectionString}",
            connectionString,
            includePassword: false);

        Assert.Equal("Npgsql connected to postgres in /tmp/migration-tester-x; used ***", redacted);
    }
}
