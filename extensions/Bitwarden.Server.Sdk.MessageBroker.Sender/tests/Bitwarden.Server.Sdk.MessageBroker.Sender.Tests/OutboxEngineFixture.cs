using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public abstract class OutboxEngineFixture : IAsyncLifetime
{
    public ShopContext Database()
    {
        var options = new DbContextOptionsBuilder<ShopContext>();
        Configure(options);
        return new ShopContext(options.Options);
    }

    public void Configure(DbContextOptionsBuilder options)
    {
        ConfigureEngine(options);
        // This process opens every engine: past twenty option sets is by design here.
        options.ConfigureWarnings(warnings => warnings.Log(CoreEventId.ManyServiceProvidersCreatedWarning));
    }

    public async ValueTask InitializeAsync()
    {
        await StartAsync();
        await using var database = Database();
        await database.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
    }

    public abstract ValueTask DisposeAsync();

    protected abstract Task StartAsync();

    protected abstract void ConfigureEngine(DbContextOptionsBuilder options);
}
