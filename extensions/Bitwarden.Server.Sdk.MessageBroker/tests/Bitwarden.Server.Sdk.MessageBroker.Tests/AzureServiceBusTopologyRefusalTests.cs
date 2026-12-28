using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

// The emulator reports a missing entity as an outage, so these tests raise Azure Service Bus's own errors.
public class AzureServiceBusTopologyRefusalTests
{
    [Fact(Timeout = 30 * 1000)]
    public async Task ServiceWhoseSubscriptionAndQueueAreMissingStopsAndNamesThem()
    {
        await AssertStopsAsync(
            new ServiceBusException("Not found.", ServiceBusFailureReason.MessagingEntityNotFound),
            "subscription 'vault' on topic 'user.events' doesn't exist; command queue 'vault.commands' doesn't exist");
    }

    [Fact(Timeout = 30 * 1000)]
    public async Task ServiceWithoutReceiveRightsStopsAndNamesWhatItMayNotRead()
    {
        await AssertStopsAsync(
            new UnauthorizedAccessException("Listen claim required."),
            "subscription 'vault' on topic 'user.events' may not be read by the service; " +
            "command queue 'vault.commands' may not be read by the service");
    }

    private static async Task AssertStopsAsync(Exception peekFailure, string problems)
    {
        using var host = TopologyCheckTests.Build(
            new() { ["AzureServiceBusConnectionString"] = "Endpoint=sb://unused/;SharedAccessKeyName=n;SharedAccessKey=k" },
            services =>
            {
                services.AddSingleton(new AzureServiceBusConnection(new RefusingClient(peekFailure)));
                services.AddSubscriber<UserDeletedPayload, UserDeleted>("user.events", "vault");
                MessagingRequirements.DeclareCommandConsumer(services, "vault.commands", SendPushPayload.WireName);
            },
            out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await TopologyCheckTests.WaitForStopAsync(host);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, exitCode());
        var critical = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical);
        Assert.Equal(
            $"The message broker is missing topology this service needs, or the service may not use it: {problems}. " +
            "Provision the broker's topology, or set AutoProvisionTopology to true, then start the service again. Stopping.",
            critical.Message);
    }

    private sealed class RefusingClient(Exception peekFailure) : ServiceBusClient
    {
        public override ServiceBusReceiver CreateReceiver(string queueName) => new RefusingReceiver(peekFailure);

        public override ServiceBusReceiver CreateReceiver(string topicName, string subscriptionName) => new RefusingReceiver(peekFailure);

        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class RefusingReceiver(Exception peekFailure) : ServiceBusReceiver
    {
        public override Task<ServiceBusReceivedMessage> PeekMessageAsync(long? fromSequenceNumber = null, CancellationToken cancellationToken = default) =>
            Task.FromException<ServiceBusReceivedMessage>(peekFailure);

        public override Task CloseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
