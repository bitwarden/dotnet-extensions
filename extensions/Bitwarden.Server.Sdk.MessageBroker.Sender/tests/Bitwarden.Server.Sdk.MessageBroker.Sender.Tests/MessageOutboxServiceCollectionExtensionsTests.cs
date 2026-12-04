using Microsoft.Extensions.DependencyInjection;
using static Bitwarden.Server.Sdk.MessageBroker.Sender.Tests.OutboxTestHost;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class MessageOutboxServiceCollectionExtensionsTests : IAsyncDisposable
{
    private readonly OutboxTestHost _outbox = new();

    public ValueTask DisposeAsync() => _outbox.DisposeAsync();

    [Fact]
    public async Task TheInjectedPublisherIsTheOutbox()
    {
        var host = await _outbox.BuildAsync();
        await using var scope = host.Services.CreateAsyncScope();

        Assert.StartsWith("OutboxPublisher", Sender<OrderPlacedPayload, OrderPlaced>(scope.ServiceProvider, Topic).GetType().Name);
    }

    [Fact]
    public void AMessageTypeAlreadySentStraightToTheBrokerIsRefused()
    {
        var services = new ServiceCollection();
        services.AddPublisher<OrderPlacedPayload, OrderPlaced>(Topic);

        var refused = Assert.Throws<InvalidOperationException>(() =>
            services.AddOutboxPublisher<OrderPlacedPayload, OrderPlaced, ShopContext>(Topic));
        Assert.Equal(
            "'order.placed' to 'shop.events' is already registered to send straight to the broker. " +
            "Register it through the outbox only, so a send can't be lost.",
            refused.Message);
    }

    // One service sending to its own command queue.

    [Fact(Timeout = 60 * 1000)]
    public async Task ACommandTheServiceSendsItselfIsReceivedByIt()
    {
        var host = await _outbox.BuildAsync(start: true);

        await SendAsync<SendReceiptPayload, SendReceipt>(host, new SendReceipt(21), "self-21");

        Assert.Equal((SendReceiptPayload.WireName, 21, "self-21"), await host.Services.GetRequiredService<Received>().WaitForAsync(21));
    }

    [Fact]
    public void AnotherPayloadUnderTheSameNameOnTheServicesOwnQueueIsRefused()
    {
        var services = new ServiceCollection();
        services.AddOutboxCommandSender<SendReceiptPayload, SendReceipt, ShopContext>(Queue);

        var refused = Assert.Throws<InvalidOperationException>(() =>
            services.AddCommandConsumer<ImpostorReceiptPayload, ImpostorReceipt, ImpostorReceiptConsumer>(Queue));
        Assert.Equal(
            "Topic 'mail.commands' already has family wire name 'send.receipt' claimed by payload 'SendReceiptPayload'. " +
            "Cannot also claim it for 'ImpostorReceiptPayload'. " +
            "Each family wire name must identify exactly one payload shape within a topic.",
            refused.Message);
    }
}
