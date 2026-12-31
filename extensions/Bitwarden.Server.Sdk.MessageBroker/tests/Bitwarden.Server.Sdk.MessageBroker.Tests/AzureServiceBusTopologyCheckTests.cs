using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

[Collection(AzureServiceBusCollection.Name)]
public class AzureServiceBusTopologyCheckTests
{
    private readonly AzureServiceBusFixture _fixture;

    public AzureServiceBusTopologyCheckTests(AzureServiceBusFixture fixture)
    {
        _fixture = fixture;
    }

    // The emulator reports a missing entity as an outage, so only existing topology can be tested here.
    [Fact(Timeout = 60 * 1000)]
    public async Task ServiceWhoseSubscriptionsAndQueueExistKeepsRunning()
    {
        using var host = TopologyCheckTests.Build(
            new() { ["AzureServiceBusConnectionString"] = _fixture.GetConnectionString() },
            services =>
            {
                // Requirement only for the queue: a consumer would take the other tests' commands.
                services.AddSubscriber<UserCreatedPayload, UserCreated>("behavior", "pm");
                services.AddSubscriber<UserDeletedPayload, UserDeleted>("behavior", "behavior");
                MessagingRequirements.DeclareCommandConsumer(services, "commands", SendPushPayload.WireName);
            },
            out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information, "has the topology this service needs (3 objects checked)");
        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested;
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.False(stopping);
        Assert.Null(exitCode());
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task ServiceThatOnlyPublishesSaysNothingCouldBeChecked()
    {
        using var host = TopologyCheckTests.Build(
            new() { ["AzureServiceBusConnectionString"] = _fixture.GetConnectionString() },
            services => services.AddPublisher<UserCreatedPayload, UserCreated>("behavior"),
            out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information,
            "None of this service's topology can be checked on this broker: topic 'behavior'");
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Null(exitCode());
        Assert.DoesNotContain(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Message.Contains("has the"));
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task ServiceThatSubscribesAndSendsNamesWhatCouldNotBeChecked()
    {
        using var host = TopologyCheckTests.Build(
            new() { ["AzureServiceBusConnectionString"] = _fixture.GetConnectionString() },
            services =>
            {
                services.AddPublisher<UserCreatedPayload, UserCreated>("behavior");
                services.AddSubscriber<UserCreatedPayload, UserCreated>("behavior", "pm");
                services.AddCommandSender<SendMailPayload, SendMail>("commands");
            },
            out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information,
            "The message broker has the 1 objects checked; these can't be checked on this broker: topic 'behavior'; command queue 'commands' (sent to).");
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Null(exitCode());
    }
}
