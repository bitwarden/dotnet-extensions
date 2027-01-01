using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public sealed class PublisherTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RawCommandReachesItsQueueAsWrittenWithAVersionThisBuildDoesNotKnow()
    {
        using var host = new HostBuilder()
            .ConfigureServices(services => services.AddCommandSender<SendMailPayload, SendMail>("mail"))
            .Build();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<SendMailPayload, SendMail>>(
            MessageBrokerKeys.Publisher<SendMailPayload>("mail"));
        var body = """[{"$type":"v2","Id":11,"Language":"fr"},{"$type":"v1","Id":11}]"""u8.ToArray();

        await publisher.SendRawAsync(body, "message-11", Token);

        await foreach (var message in host.Services.GetRequiredKeyedService<ChannelCommandQueue>("mail").ReceiveAsync(() => { }, Token))
        {
            Assert.Equal(body, message.Body.ToArray());
            Assert.Equal("message-11", message.MessageId);
            break;
        }
    }

    [Fact]
    public async Task RawSendRefusesAnInvalidIdentifierBeforeSending()
    {
        var publisher = new RawPublisher();

        await Assert.ThrowsAsync<ArgumentException>(() => publisher.SendRawAsync(new byte[] { 1 }, "注文-123", Token));

        Assert.False(publisher.SentRaw);
    }

    [Fact]
    public async Task RawSendIsRefusedByAPublisherThatDoesNotSupportIt()
    {
        var publisher = new PlainPublisher<ValidChainPayload, ValidChainCeiling>();

        await Assert.ThrowsAsync<NotSupportedException>(() => publisher.SendRawAsync(new byte[] { 1 }, "message-1", Token));
    }

    [Fact]
    public void ToVariantsReturnsEveryVersionCeilingFirstEachTimeItIsCalled()
    {
        var publish = new PlainPublisher<ValidChainPayload, ValidChainCeiling>().Publish(new ValidChainCeiling());
        Type[] expected = [typeof(ValidChainCeiling), typeof(ValidChainMiddle), typeof(ValidChainFloor)];

        Assert.Equal(expected, publish.ToVariants().Select(variant => variant.GetType()));
        Assert.Equal(expected, publish.ToVariants().Select(variant => variant.GetType()));
    }

    [Fact]
    public void FinishingOneBuilderTwoWaysKeepsEachMessagesOwnData()
    {
        var publish = new PlainPublisher<OrderPlacedPayload, OrderPlacedPayload.V2>()
            .Publish(new OrderPlacedPayload.V2(Guid.NewGuid(), CustomerId: null));
        var firstAddress = Guid.NewGuid();
        var secondAddress = Guid.NewGuid();

        var first = publish.With(new OrderPlacedPayload.ShippingAddressAssist(firstAddress));
        var second = publish.With(new OrderPlacedPayload.ShippingAddressAssist(secondAddress));

        Assert.Equal([firstAddress], first.ToVariants().OfType<OrderPlacedPayload.V1>().Select(floor => floor.ShippingAddressId));
        Assert.Equal([secondAddress], second.ToVariants().OfType<OrderPlacedPayload.V1>().Select(floor => floor.ShippingAddressId));
    }

    [Fact]
    public void BuilderExposesThePublisherItSendsThrough()
    {
        var publisher = new PlainPublisher<ValidChainPayload, ValidChainCeiling>();

        Assert.Same(publisher, publisher.Publish(new ValidChainCeiling()).Publisher);
    }

    private class PlainPublisher<TPayload, TCeiling> : Publisher<TPayload, TCeiling>
        where TPayload : PayloadCeiling<TPayload, TCeiling>, IPayloadVariants<TPayload>
        where TCeiling : Payload<TPayload>.ICeiling
    {
        protected internal override Task SendAsync(
            IReadOnlyList<Payload<TPayload>.IVariant> variants, string messageId, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class RawPublisher : PlainPublisher<ValidChainPayload, ValidChainCeiling>
    {
        public bool SentRaw { get; private set; }

        protected internal override Task SendRawCoreAsync(ReadOnlyMemory<byte> body, string messageId, CancellationToken cancellationToken)
        {
            SentRaw = true;
            return Task.CompletedTask;
        }
    }
}
