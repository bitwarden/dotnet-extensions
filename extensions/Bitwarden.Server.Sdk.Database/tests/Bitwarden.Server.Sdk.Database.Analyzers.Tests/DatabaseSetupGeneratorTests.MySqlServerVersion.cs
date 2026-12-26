using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Bitwarden.Server.Sdk.Database.Analyzers.Tests;

public partial class DatabaseSetupGeneratorTests
{
    [Fact]
    public async Task MySqlServerVersion_IsDetectedOncePerServer()
    {
        var assembly = EmitAndLoad(RunGenerator(await BuildCompilationAsync(SchemaWithMigration)));
        await using var server = FakeMySqlServer.Start();
        await using var other = FakeMySqlServer.Start();

        for (var i = 0; i < 5; i++)
        {
            ResolveContextFromNewProvider(assembly, server.ConnectionString("orders"));
        }

        // The version belongs to the server, so another database or account on it doesn't ask again.
        ResolveContextFromNewProvider(assembly, server.ConnectionString("vault", user: "someone-else"));
        Assert.Equal(1, server.AcceptedConnections);

        // Another server is asked its own.
        ResolveContextFromNewProvider(assembly, other.ConnectionString("orders"));
        ResolveContextFromNewProvider(assembly, other.ConnectionString("orders"));
        Assert.Equal(1, other.AcceptedConnections);
    }

    [Fact]
    public async Task MySqlServerVersion_FailedDetectionIsNotCached()
    {
        var assembly = EmitAndLoad(RunGenerator(await BuildCompilationAsync(SchemaWithMigration)));
        await using var server = FakeMySqlServer.Start();
        var connectionString = server.ConnectionString("orders");

        server.CloseBeforeHandshake = true;
        Assert.Throws<MySqlException>(() => ResolveContextFromNewProvider(assembly, connectionString));
        Assert.Throws<MySqlException>(() => ResolveContextFromNewProvider(assembly, connectionString));
        Assert.Equal(2, server.AcceptedConnections);

        // Once the server answers, the next build asks it, and the builds after that don't.
        server.CloseBeforeHandshake = false;
        ResolveContextFromNewProvider(assembly, connectionString);
        ResolveContextFromNewProvider(assembly, connectionString);
        Assert.Equal(3, server.AcceptedConnections);
    }

    private static void ResolveContextFromNewProvider(Assembly generated, string connectionString)
    {
        using var provider = BuildProviderFor(generated, DatabaseProvider.MySql, connectionString);
        using var scope = provider.CreateScope();

        var context = (DbContext)scope.ServiceProvider.GetRequiredService(generated.GetType("My.App.MyDatabaseContext")!);

        Assert.Equal("Pomelo.EntityFrameworkCore.MySql", context.Database.ProviderName);
    }
}
