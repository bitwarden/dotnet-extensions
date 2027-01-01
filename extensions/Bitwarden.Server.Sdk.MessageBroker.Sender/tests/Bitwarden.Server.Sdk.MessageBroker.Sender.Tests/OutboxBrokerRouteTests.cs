using Microsoft.Extensions.DependencyInjection;
using static Bitwarden.Server.Sdk.MessageBroker.Sender.Tests.OutboxTestHost;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class OutboxBrokerRouteTests : IAsyncDisposable
{
    private readonly OutboxTestHost _outbox = new();

    public ValueTask DisposeAsync() => _outbox.DisposeAsync();

    [Fact(Timeout = 60 * 1000)]
    public async Task ACommandIsDeliveredToItsQueue()
    {
        var host = await _outbox.BuildAsync(start: true);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await Sender<SendReceiptPayload, SendReceipt>(scope.ServiceProvider, Queue).Publish(new SendReceipt(9))
                .SendAsync("message-9", Token);
            await scope.ServiceProvider.GetRequiredService<ShopContext>().SaveChangesAsync(Token);
        }

        var received = await host.Services.GetRequiredService<Received>().WaitForAsync(9);
        Assert.Equal((SendReceiptPayload.WireName, "message-9"), (received.Type, received.MessageId));
    }

    [Fact]
    public async Task AStoredBodyIsSentAsWrittenEvenWithAVersionThisBuildDoesNotKnow()
    {
        var broker = new RawSendRecorder();
        var host = await _outbox.BuildAsync(services => services.AddKeyedSingleton<Publisher<SendReceiptPayload, SendReceipt>>(
            MessageBrokerKeys.DirectPublisher<SendReceiptPayload>(Queue), broker));
        var body = """[{"$type":"v2","OrderId":11,"Currency":"EUR"},{"$type":"v1","OrderId":11}]"""u8.ToArray();
        await InsertAsync(host, new OutboxMessage
        {
            MessageId = "versions",
            Destination = Queue,
            MessageType = SendReceiptPayload.WireName,
            Body = body,
        });

        await Dispatcher(host).DispatchAsync(Token);

        var sent = Assert.Single(broker.Sent);
        Assert.Equal(body, sent.Body);
        Assert.Equal("versions", sent.MessageId);
        Assert.Empty(await RowsAsync(host));
    }
}
