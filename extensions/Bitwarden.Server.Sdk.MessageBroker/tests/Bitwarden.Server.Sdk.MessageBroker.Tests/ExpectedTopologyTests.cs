using Bitwarden.Server.Sdk.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public class ExpectedTopologyTests
{
    [Fact]
    public void EachObjectIsListedOnceWhenSeveralFamiliesUseIt()
    {
        var services = new ServiceCollection();
        services.AddPublisher<UserCreatedPayload, UserCreated>("user.events");
        services.AddPublisher<UserDeletedPayload, UserDeleted>("user.events");
        services.AddSubscriber<UserDeletedPayload, UserDeleted>("user.events", "vault");
        services.AddCommandSender<SendMailPayload, SendMail>("notification.commands");
        services.AddCommandSender<SendPushPayload, SendPush>("notification.commands");
        services.AddCommandConsumer<SendPushPayload, SendPush, SendPushConsumer>("vault.commands");
        services.AddCommandConsumer<SendMailPayload, SendMail, SendMailConsumer>("vault.commands");
        using var provider = services.BuildServiceProvider();

        var expected = ExpectedTopology.From(provider.GetRequiredService<IOptions<InfrastructureOptions>>().Value.Requirements);

        Assert.Equal(["user.events"], expected.Topics);
        Assert.Equal([("user.events", "vault", UserDeletedPayload.WireName)], expected.Subscriptions);
        Assert.Equal(["vault.commands"], expected.CommandQueues);
        Assert.Equal(["notification.commands"], expected.SentToQueues);
    }
}
