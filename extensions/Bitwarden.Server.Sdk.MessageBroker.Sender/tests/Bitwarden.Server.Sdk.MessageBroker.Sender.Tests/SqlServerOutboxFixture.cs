using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

// Retries transient failures, as a cloud deployment does.
public sealed class SqlServerOutboxFixture : OutboxEngineFixture
{
    private const string Image = "mcr.microsoft.com/mssql/server@sha256:4402d880dd4c34bfa7d8705e56a86cd6c88da80a1f6bbbe741f999e76264a090"; // 2022 (16.0.4295.3)

    private readonly MsSqlContainer _container = new MsSqlBuilder().WithImage(Image).Build();

    public override async ValueTask DisposeAsync() => await _container.DisposeAsync();

    protected override Task StartAsync() => _container.StartAsync(TestContext.Current.CancellationToken);

    protected override void ConfigureEngine(DbContextOptionsBuilder options) =>
        options.UseSqlServer(_container.GetConnectionString(), sql => sql.EnableRetryOnFailure());
}
