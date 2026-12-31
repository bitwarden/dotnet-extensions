using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public class RabbitTopologyCheckTests : IClassFixture<RabbitBehaviorTests.RabbitFixture>
{
    private readonly RabbitBehaviorTests.RabbitFixture _fixture;
    private readonly string _prefix = Guid.NewGuid().ToString("N")[..8];

    public RabbitTopologyCheckTests(RabbitBehaviorTests.RabbitFixture fixture)
    {
        _fixture = fixture;
    }

    private string Topic => $"{_prefix}.events";
    private string OwnQueue => $"{_prefix}.commands";
    private string OtherQueue => $"{_prefix}.other.commands";

    private void Register(IServiceCollection services)
    {
        services.AddPublisher<UserCreatedPayload, UserCreated>(Topic);
        services.AddSubscriber<UserDeletedPayload, UserDeleted>(Topic, "vault");
        services.AddCommandConsumer<SendPushPayload, SendPush, SendPushConsumer>(OwnQueue);
        services.AddCommandSender<SendMailPayload, SendMail>(OtherQueue);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task ServiceWhoseTopologyExistsKeepsRunning()
    {
        await DeclareTopologyAsync();
        using var host = TopologyCheckTests.Build(new() { ["RabbitUri"] = _fixture.GetUri() }, Register, out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information, "has the topology this service needs");
        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested;
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.False(stopping);
        Assert.Null(exitCode());
    }

    // The rights BROKER-TOPOLOGY.md gives a service: write to its exchanges, read its queues, configure nothing.
    [Fact(Timeout = 60 * 1000)]
    public async Task ServiceWithOnlyTheDocumentedRightsKeepsRunning()
    {
        await DeclareTopologyAsync();
        var user = $"s{_prefix}";
        await _fixture.AddUserAsync(user, "password", "^$",
            $"^({Regex.Escape(Topic)}|{Regex.Escape(OtherQueue)})$",
            $"^({Regex.Escape($"{Topic}.vault")}|{Regex.Escape(OwnQueue)})$");
        using var host = TopologyCheckTests.Build(new() { ["RabbitUri"] = _fixture.GetUri(user, "password") }, Register, out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information, "has the topology this service needs (4 objects checked)");
        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested;
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.False(stopping);
        Assert.Null(exitCode());
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task ServiceWhoseTopologyIsMissingStopsAndNamesWhatIsMissing()
    {
        using var host = TopologyCheckTests.Build(new() { ["RabbitUri"] = _fixture.GetUri() }, Register, out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await TopologyCheckTests.WaitForStopAsync(host);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, exitCode());
        var critical = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical);
        Assert.Equal(
            "The message broker is missing topology this service needs, or the service may not use it: " +
            $"topic exchange '{Topic}' doesn't exist; subscription queue '{Topic}.vault' doesn't exist; " +
            $"command queue '{OwnQueue}' doesn't exist; exchange of the command queue '{OtherQueue}' doesn't exist. " +
            "Provision the broker's topology, or set AutoProvisionTopology to true, then start the service again. Stopping.",
            critical.Message);
    }

    // RabbitMQ refuses a passive declare of an object the user has no rights to, whether or not it exists.
    [Fact(Timeout = 60 * 1000)]
    public async Task ObjectsTheServiceHasNoRightsToAreReportedAsTheBrokerAnswers()
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ConnectionFactory { Uri = new Uri(_fixture.GetUri()) };
        await using (var connection = await factory.CreateConnectionAsync(token))
        await using (var channel = await connection.CreateChannelAsync(cancellationToken: token))
        {
            await channel.ExchangeDeclareAsync(Topic, ExchangeType.Topic, durable: true, cancellationToken: token);
        }
        var user = $"u{_prefix}";
        await _fixture.AddUserAsync(user, "password", "^$", "^$", "^$");
        var missingTopic = $"{_prefix}.missing.events";

        using var host = TopologyCheckTests.Build(new() { ["RabbitUri"] = _fixture.GetUri(user, "password") }, services =>
        {
            services.AddPublisher<UserCreatedPayload, UserCreated>(Topic);
            services.AddPublisher<UserDeletedPayload, UserDeleted>(missingTopic);
        }, out var exitCode);
        await host.StartAsync(token);

        await TopologyCheckTests.WaitForStopAsync(host);
        await host.StopAsync(token);

        Assert.Equal(1, exitCode());
        var critical = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical);
        Assert.Equal(
            "The message broker is missing topology this service needs, or the service may not use it: " +
            $"topic exchange '{Topic}' is missing or the service may not use it; " +
            $"topic exchange '{missingTopic}' is missing or the service may not use it. " +
            "Provision the broker's topology, or set AutoProvisionTopology to true, then start the service again. Stopping.",
            critical.Message);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task TheCheckCanBeTurnedOff()
    {
        using var host = TopologyCheckTests.Build(
            new() { ["RabbitUri"] = _fixture.GetUri(), ["VerifyTopologyAtStartup"] = "false" },
            services => services.AddPublisher<UserCreatedPayload, UserCreated>(Topic), out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await Task.Delay(1000, TestContext.Current.CancellationToken);
        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested;
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.False(stopping);
        Assert.Null(exitCode());
    }

    private async Task DeclareTopologyAsync()
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ConnectionFactory { Uri = new Uri(_fixture.GetUri()) };
        await using var connection = await factory.CreateConnectionAsync(token);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: token);
        await channel.ExchangeDeclareAsync(Topic, ExchangeType.Topic, durable: true, cancellationToken: token);
        await channel.QueueDeclareAsync($"{Topic}.vault", durable: true, exclusive: false, autoDelete: false, cancellationToken: token);
        foreach (var queue in new[] { OwnQueue, OtherQueue })
        {
            await channel.ExchangeDeclareAsync(queue, ExchangeType.Direct, durable: true, cancellationToken: token);
            await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false, cancellationToken: token);
            await channel.QueueBindAsync(queue, queue, queue, cancellationToken: token);
        }
    }
}
