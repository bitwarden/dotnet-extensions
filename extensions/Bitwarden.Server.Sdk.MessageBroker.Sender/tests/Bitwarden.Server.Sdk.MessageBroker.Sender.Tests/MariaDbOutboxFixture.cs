using Microsoft.EntityFrameworkCore;
using Testcontainers.MariaDb;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class MariaDbOutboxFixture : OutboxEngineFixture
{
    private const string Image = "mariadb@sha256:d1891ede5a559f1086f55053bb8cc1569b0298338c4d72d71725a7f74f6ba620"; // 11.4.13

    private readonly MariaDbContainer _container = new MariaDbBuilder().WithImage(Image).Build();
    private ServerVersion? _version;

    public override async ValueTask DisposeAsync() => await _container.DisposeAsync();

    protected override Task StartAsync() => _container.StartAsync(TestContext.Current.CancellationToken);

    protected override void ConfigureEngine(DbContextOptionsBuilder options) =>
        options.UseMySql(_container.GetConnectionString(), _version ??= ServerVersion.AutoDetect(_container.GetConnectionString()));
}
