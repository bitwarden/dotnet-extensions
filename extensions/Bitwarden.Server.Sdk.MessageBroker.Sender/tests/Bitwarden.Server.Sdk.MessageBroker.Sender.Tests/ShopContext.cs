using Microsoft.EntityFrameworkCore;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options), IMessageOutboxContext
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) => MessageOutbox.Apply(modelBuilder);
}
