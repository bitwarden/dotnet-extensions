using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public sealed class OutboxRegistrationTests
{
    [Fact]
    public void DirectPublisherLeavesTheUsualKeyFree()
    {
        var services = new ServiceCollection();

        services.AddDirectPublisher<MyItemPayload, MyItem>("items");

        Assert.Equal([MessageBrokerKeys.DirectPublisher<MyItemPayload>("items")], PublisherKeys<MyItemPayload, MyItem>(services));
    }

    [Fact]
    public void DirectCommandSenderLeavesTheUsualKeyFree()
    {
        var services = new ServiceCollection();

        services.AddDirectCommandSender<SendMailPayload, SendMail>("mail");

        Assert.Equal([MessageBrokerKeys.DirectPublisher<SendMailPayload>("mail")], PublisherKeys<SendMailPayload, SendMail>(services));
    }

    [Fact]
    public void MessageSerializerIsRegisteredWithoutAPublisher()
    {
        var services = new ServiceCollection();

        services.AddMessageSerializer<MyItemPayload, MyItem>("local");

        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetRequiredKeyedService<IMessageSerializer>(MessageBrokerKeys.Publisher<MyItemPayload>("local")));
        Assert.Empty(PublisherKeys<MyItemPayload, MyItem>(services));
    }

    [Fact]
    public void MessageSerializerRefusesAnInvalidChain()
    {
        Assert.Throws<AggregateException>(() =>
            new ServiceCollection().AddMessageSerializer<CyclePayload, CycleCeiling>("local"));
    }

    private static IEnumerable<object?> PublisherKeys<TPayload, TCeiling>(IServiceCollection services)
        where TPayload : PayloadCeiling<TPayload, TCeiling>, IPayloadVariants<TPayload>
        where TCeiling : Payload<TPayload>.ICeiling =>
        services.Where(descriptor => descriptor.ServiceType == typeof(Publisher<TPayload, TCeiling>)).Select(descriptor => descriptor.ServiceKey);
}
