using Microsoft.EntityFrameworkCore;
using Testcontainers.MySql;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

// Microting's fork, because Pomelo's own releases stop at EF Core 9.
public sealed class MySqlOutboxFixture : OutboxEngineFixture
{
    private const string Image = "mysql@sha256:6ea90827b1100f8f2ae306a539f86d2c264a26ed435a2a9f75551dd5c3aeb242"; // 8.4.11

    private readonly MySqlContainer _container = new MySqlBuilder().WithImage(Image).Build();
    private ServerVersion? _version;

    public override async ValueTask DisposeAsync() => await _container.DisposeAsync();

    protected override Task StartAsync() => _container.StartAsync(TestContext.Current.CancellationToken);

    protected override void ConfigureEngine(DbContextOptionsBuilder options) =>
        options.UseMySql(_container.GetConnectionString(), _version ??= ServerVersion.AutoDetect(_container.GetConnectionString()));
}
