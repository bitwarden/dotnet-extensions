using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

// The emulator reports a missing entity as an outage, so these tests raise Azure Service Bus's own errors.
public class AzureServiceBusTopologyRefusalTests
{
    private const string UnusedConnectionString = "Endpoint=sb://unused/;SharedAccessKeyName=n;SharedAccessKey=k";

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

    [Fact(Timeout = 30 * 1000)]
    public async Task ServiceThatCannotReachItsNamespaceKeepsRunning()
    {
        var unreachable = new ServiceBusException("Unreachable.", ServiceBusFailureReason.ServiceCommunicationProblem);
        using var host = BuildWithCommandQueue(() => Task.FromException<ServiceBusReceivedMessage>(unreachable), out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Warning, "Couldn't check the message broker's topology yet; trying again in 00:00:02.");
        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested;
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.False(stopping);
        Assert.Null(exitCode());
        Assert.DoesNotContain(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical);
    }

    [Fact(Timeout = 30 * 1000)]
    public async Task ServiceStopsWithoutWaitingForAPeekThatIgnoresCancellation()
    {
        var peeking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var neverAnswered = new TaskCompletionSource<ServiceBusReceivedMessage>();
        using var host = BuildWithCommandQueue(() =>
        {
            peeking.SetResult();
            return neverAnswered.Task;
        }, out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);
        await peeking.Task.WaitAsync(TestContext.Current.CancellationToken);

        await host.StopAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Null(exitCode());
    }

    private static IHost BuildWithCommandQueue(Func<Task<ServiceBusReceivedMessage>> peek, out Func<int?> exitCode) =>
        TopologyCheckTests.Build(
            new() { ["AzureServiceBusConnectionString"] = UnusedConnectionString },
            services =>
            {
                services.AddSingleton(new AzureServiceBusConnection(new StandInClient(peek)));
                services.AddPublisher<UserCreatedPayload, UserCreated>("user.events");
                MessagingRequirements.DeclareCommandConsumer(services, "vault.commands", SendPushPayload.WireName);
            },
            out exitCode);

    private static async Task AssertStopsAsync(Exception peekFailure, string problems)
    {
        using var host = TopologyCheckTests.Build(
            new() { ["AzureServiceBusConnectionString"] = UnusedConnectionString },
            services =>
            {
                services.AddSingleton(new AzureServiceBusConnection(new StandInClient(() => Task.FromException<ServiceBusReceivedMessage>(peekFailure))));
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

    private sealed class StandInClient(Func<Task<ServiceBusReceivedMessage>> peek) : ServiceBusClient
    {
        public override ServiceBusReceiver CreateReceiver(string queueName) => new StandInReceiver(peek);

        public override ServiceBusReceiver CreateReceiver(string topicName, string subscriptionName) => new StandInReceiver(peek);

        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StandInReceiver(Func<Task<ServiceBusReceivedMessage>> peek) : ServiceBusReceiver
    {
        public override Task<ServiceBusReceivedMessage> PeekMessageAsync(long? fromSequenceNumber = null, CancellationToken cancellationToken = default) =>
            peek();

        public override Task CloseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
