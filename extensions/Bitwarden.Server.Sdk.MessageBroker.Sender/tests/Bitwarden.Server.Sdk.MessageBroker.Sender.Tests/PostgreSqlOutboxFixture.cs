using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class PostgreSqlOutboxFixture : OutboxEngineFixture
{
    private const string Image = "postgres@sha256:9e2cf6287f25c3151f4c9421ccce2b17f3e60061c111a29165e0d2cdd9ff0a97"; // 16.15

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder().WithImage(Image).Build();

    public override async ValueTask DisposeAsync() => await _container.DisposeAsync();

    protected override Task StartAsync() => _container.StartAsync(TestContext.Current.CancellationToken);

    protected override void ConfigureEngine(DbContextOptionsBuilder options) =>
        options.UseNpgsql(_container.GetConnectionString());
}
