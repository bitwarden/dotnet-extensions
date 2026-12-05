namespace Bitwarden.Server.Sdk.Database.Testing.Tests;

public class TestDatabaseProvisionerTests
{
    [Fact]
    public async Task GetConnectionStringAsync_Sqlite_IsATemporaryFileSharedByTheProcess()
    {
        var first = await TestDatabaseProvisioner.GetConnectionStringAsync(DatabaseProvider.Sqlite);
        var second = await TestDatabaseProvisioner.GetConnectionStringAsync(DatabaseProvider.Sqlite);

        Assert.StartsWith($"Data Source={Path.GetTempPath()}", first);
        Assert.EndsWith(".db", first);
        Assert.Equal(first, second);
    }
}
