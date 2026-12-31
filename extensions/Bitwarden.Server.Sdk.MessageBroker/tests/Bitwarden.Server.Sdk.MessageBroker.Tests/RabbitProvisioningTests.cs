using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public class RabbitProvisioningTests : IClassFixture<RabbitBehaviorTests.RabbitFixture>
{
    private readonly RabbitBehaviorTests.RabbitFixture _fixture;
    private readonly string _prefix = Guid.NewGuid().ToString("N")[..8];

    public RabbitProvisioningTests(RabbitBehaviorTests.RabbitFixture fixture)
    {
        _fixture = fixture;
    }

    private string Topic => $"{_prefix}.events";
    private string Queue => $"{_prefix}.commands";

    private void Register(IServiceCollection services)
    {
        services.AddSingleton<RetryDelayTests.DeliveryClock>();
        services.AddPublisher<MyItemPayload, MyItem>(Topic);
        // Returned for redelivery until the queue's delivery limit dead-letters it.
        services.AddMessageConsumer<MyItemPayload, MyItem, RetryDelayTests.AlwaysFailsItemConsumer>(Topic, "vault", retry => retry.MaxDeliveries = 5);
        services.AddCommandSender<SendMailPayload, SendMail>(Queue);
        services.AddCommandConsumer<SendMailPayload, SendMail, RetryDelayTests.AlwaysFailsMailConsumer>(Queue);
    }

    private Dictionary<string, string?> Config(string? uri = null) => new()
    {
        ["RabbitUri"] = uri ?? _fixture.GetUri(),
        ["AutoProvisionTopology"] = "true",
        ["MaxDeliveryCount"] = "2",
    };

    [Fact(Timeout = 90 * 1000)]
    public async Task AServiceCreatesItsTopologyAndUsesIt()
    {
        var token = TestContext.Current.CancellationToken;
        using var host = TopologyCheckTests.Build(Config(), Register, out var exitCode);
        await host.StartAsync(token);
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information, "Created topology this service needs");

        await host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(MessageBrokerKeys.Publisher<MyItemPayload>(Topic))
            .Publish(new MyItem(1)).SendAsync(token);
        await host.Services.GetRequiredKeyedService<Publisher<SendMailPayload, SendMail>>(MessageBrokerKeys.Publisher<SendMailPayload>(Queue))
            .Publish(new SendMail(1)).SendAsync(token);

        // The event is delivered twice, MaxDeliveryCount, before the queue's limit dead-letters it; the
        // command once, since its consumer dead-letters on the first failure.
        Assert.NotNull(await GetDeadLetteredAsync($"dead-letter.{Topic}.vault"));
        Assert.NotNull(await GetDeadLetteredAsync($"dead-letter.{Queue}"));
        await host.StopAsync(token);

        Assert.Equal(3, host.Services.GetRequiredService<RetryDelayTests.DeliveryClock>().Count);
        Assert.Null(exitCode());
        var created = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Message.StartsWith("Created topology")).Message;
        Assert.Contains($"topic exchange '{Topic}'", created);
        Assert.Contains($"subscription queue '{Topic}.vault'", created);
        Assert.Contains($"command queue '{Queue}'", created);
        Assert.Contains($"command queue exchange '{Queue}'", created);
    }

    [Fact(Timeout = 90 * 1000)]
    public async Task ASecondStartFindsItAllAndLeavesWhatAnOperatorMadeAlone()
    {
        var token = TestContext.Current.CancellationToken;
        // Made as definitions.json makes it, without arguments, so provisioning must leave it alone.
        var factory = new ConnectionFactory { Uri = new Uri(_fixture.GetUri()) };
        await using (var connection = await factory.CreateConnectionAsync(token))
        await using (var channel = await connection.CreateChannelAsync(cancellationToken: token))
        {
            await channel.QueueDeclareAsync($"{Topic}.vault", durable: true, exclusive: false, autoDelete: false,
                arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" }, cancellationToken: token);
        }

        using (var first = TopologyCheckTests.Build(Config(), Register, out var firstExit))
        {
            await first.StartAsync(token);
            await TopologyCheckTests.WaitForLogAsync(first, LogLevel.Information, "Created topology this service needs");
            await first.StopAsync(token);
            Assert.Null(firstExit());
            Assert.DoesNotContain($"subscription queue '{Topic}.vault'",
                first.Services.GetFakeLogCollector().GetSnapshot().Single(record => record.Message.StartsWith("Created topology")).Message);
        }

        using var second = TopologyCheckTests.Build(Config(), Register, out var secondExit);
        await second.StartAsync(token);
        await TopologyCheckTests.WaitForLogAsync(second, LogLevel.Information, "already has the topology this service needs");
        await second.StopAsync(token);
        Assert.Null(secondExit());
    }

    [Fact(Timeout = 90 * 1000)]
    public async Task AServiceThatMayNotCreateItsTopologyStopsAndNamesIt()
    {
        var token = TestContext.Current.CancellationToken;
        var user = $"p{_prefix}";
        await _fixture.AddUserAsync(user, "password", "^$", ".*", ".*");

        using var host = TopologyCheckTests.Build(Config(_fixture.GetUri(user, "password")),
            services => services.AddPublisher<MyItemPayload, MyItem>(Topic), out var exitCode);
        await host.StartAsync(token);
        await TopologyCheckTests.WaitForStopAsync(host);
        await host.StopAsync(token);

        Assert.Equal(1, exitCode());
        var critical = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical);
        Assert.Equal(
            "The service couldn't create topology it needs on the message broker: " +
            $"topic exchange '{Topic}' couldn't be created (the broker answered 403): " +
            "the service lacks configure on it. " +
            "If the broker's topology is already provisioned, set AutoProvisionTopology to false; otherwise, give the service the rights to create it. Stopping.",
            critical.Message);
    }

    [Fact(Timeout = 90 * 1000)]
    public async Task AServiceWithNoRightsOnItsTopologyStopsAndNamesIt()
    {
        var token = TestContext.Current.CancellationToken;
        var user = $"z{_prefix}";
        await _fixture.AddUserAsync(user, "password", "^$", "^$", "^$");

        using var host = TopologyCheckTests.Build(Config(_fixture.GetUri(user, "password")),
            services => services.AddPublisher<MyItemPayload, MyItem>(Topic), out var exitCode);
        await host.StartAsync(token);
        await TopologyCheckTests.WaitForStopAsync(host);
        await host.StopAsync(token);

        Assert.Equal(1, exitCode());
        var critical = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical);
        Assert.Contains($"topic exchange '{Topic}' is missing or the service may not use it", critical.Message);
    }

    [Fact(Timeout = 90 * 1000)]
    public async Task ProvisionedTopologyWithTheNarrowestRightsIsLeftAsItIs()
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ConnectionFactory { Uri = new Uri(_fixture.GetUri()) };
        await using (var connection = await factory.CreateConnectionAsync(token))
        await using (var channel = await connection.CreateChannelAsync(cancellationToken: token))
        {
            var quorum = new Dictionary<string, object?> { ["x-queue-type"] = "quorum" };
            await channel.ExchangeDeclareAsync(Topic, ExchangeType.Topic, durable: true, cancellationToken: token);
            await channel.QueueDeclareAsync($"{Topic}.vault", durable: true, exclusive: false, autoDelete: false, arguments: quorum, cancellationToken: token);
            await channel.QueueBindAsync($"{Topic}.vault", Topic, MyItemPayload.WireName, cancellationToken: token);
            await channel.ExchangeDeclareAsync(Queue, ExchangeType.Direct, durable: true, cancellationToken: token);
            await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false, arguments: quorum, cancellationToken: token);
            await channel.QueueBindAsync(Queue, Queue, Queue, cancellationToken: token);
        }
        var user = $"n{_prefix}";
        var topic = Topic.Replace(".", "\\.");
        var queue = Queue.Replace(".", "\\.");
        await _fixture.AddUserAsync(user, "password", "^$", $"^({topic}|{queue})$", $"^({topic}\\.vault|{queue})$");

        using var host = TopologyCheckTests.Build(Config(_fixture.GetUri(user, "password")), Register, out var exitCode);
        await host.StartAsync(token);
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information, "already has the topology this service needs");
        await host.StopAsync(token);

        Assert.Null(exitCode());
        Assert.DoesNotContain(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical);
        var warning = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Warning);
        Assert.Equal(
            "Provisioning left these as they are, since the service may not change them: " +
            $"binding of queue '{Topic}.vault' to topic exchange '{Topic}' for '{MyItemPayload.WireName}'.",
            warning.Message);
    }

    // Exactly the rights BROKER-TOPOLOGY.md lists for a service that creates its own topology.
    [Fact(Timeout = 90 * 1000)]
    public async Task TheDocumentedRightsAreEnoughToProvision()
    {
        var token = TestContext.Current.CancellationToken;
        var user = $"d{_prefix}";
        var topic = Topic.Replace(".", "\\.");
        var queue = Queue.Replace(".", "\\.");
        var queues = $"{topic}\\.vault|dead-letter\\.{topic}\\.vault|{queue}|dead-letter\\.{queue}";
        await _fixture.AddUserAsync(user, "password", $"^({topic}|{queues})$", $"^({topic}|{queues})$", $"^({topic}|{queues})$");

        using var host = TopologyCheckTests.Build(Config(_fixture.GetUri(user, "password")), Register, out var exitCode);
        await host.StartAsync(token);
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information, "Created topology this service needs");
        await host.StopAsync(token);

        Assert.Null(exitCode());
        Assert.DoesNotContain(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level >= LogLevel.Warning && record.Message.Contains("Provisioning left"));
    }

    [Fact(Timeout = 90 * 1000)]
    public async Task ASubscriberWaitsForItsTopicsOwner()
    {
        var token = TestContext.Current.CancellationToken;
        var foreign = $"{_prefix}.other.events";
        using var host = TopologyCheckTests.Build(Config(),
            services => services.AddSubscriber<MyItemPayload, MyItem>(foreign, "vault"), out var exitCode);
        await host.StartAsync(token);
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Warning, $"topic exchange '{foreign}', which its owner creates");

        var factory = new ConnectionFactory { Uri = new Uri(_fixture.GetUri()) };
        await using (var connection = await factory.CreateConnectionAsync(token))
        await using (var channel = await connection.CreateChannelAsync(cancellationToken: token))
        {
            await channel.ExchangeDeclareAsync(foreign, ExchangeType.Topic, durable: true, cancellationToken: token);
        }
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information,
            "Created topology this service needs on the message broker: " +
            $"dead-letter exchange 'dead-letter.{foreign}.vault'; dead-letter queue 'dead-letter.{foreign}.vault'; subscription queue '{foreign}.vault'.");
        await host.StopAsync(token);

        Assert.Null(exitCode());
    }

    [Fact(Timeout = 90 * 1000)]
    public async Task AMissingTopicHoldsBackOnlyItsOwnSubscription()
    {
        var token = TestContext.Current.CancellationToken;
        var foreign = $"{_prefix}.other.events";
        using var host = TopologyCheckTests.Build(Config(), services =>
        {
            Register(services);
            services.AddMessageConsumer<MyItemPayload, MyItem, RetryDelayTests.AlwaysFailsItemConsumer>(foreign, "vault");
        }, out _);
        var readiness = host.Services.GetRequiredService<SubscriptionReadiness>();
        await host.StartAsync(token);

        // Only the missing topic's subscription is left waiting, though its queue exists.
        await WaitForHealthAsync(readiness, $"'{foreign}/vault' has not started receiving yet.");
        await host.Services.GetRequiredKeyedService<Publisher<SendMailPayload, SendMail>>(MessageBrokerKeys.Publisher<SendMailPayload>(Queue))
            .Publish(new SendMail(1)).SendAsync(token);
        Assert.NotNull(await GetDeadLetteredAsync($"dead-letter.{Queue}"));

        var factory = new ConnectionFactory { Uri = new Uri(_fixture.GetUri()) };
        await using (var connection = await factory.CreateConnectionAsync(token))
        await using (var channel = await connection.CreateChannelAsync(cancellationToken: token))
        {
            await channel.QueueDeclarePassiveAsync($"{foreign}.vault", token);
            await channel.ExchangeDeclareAsync(foreign, ExchangeType.Topic, durable: true, cancellationToken: token);
        }
        await WaitForHealthAsync(readiness, null);
        await host.StopAsync(token);
    }

    [Fact(Timeout = 90 * 1000)]
    public async Task ARefusedBindingStopsTheServiceOnEveryStart()
    {
        var token = TestContext.Current.CancellationToken;
        var foreign = $"{_prefix}.other.events";
        var factory = new ConnectionFactory { Uri = new Uri(_fixture.GetUri()) };
        await using (var connection = await factory.CreateConnectionAsync(token))
        await using (var channel = await connection.CreateChannelAsync(cancellationToken: token))
        {
            await channel.ExchangeDeclareAsync(foreign, ExchangeType.Topic, durable: true, cancellationToken: token);
        }
        // Every right on its own queue and dead-letter objects, but no read on the topic it binds to.
        var user = $"b{_prefix}";
        var queue = $"{foreign}.vault".Replace(".", "\\.");
        var own = $"^({queue}|dead-letter\\.{queue})$";
        await _fixture.AddUserAsync(user, "password", own, own, own);

        for (var start = 1; start <= 2; start++)
        {
            using var host = TopologyCheckTests.Build(Config(_fixture.GetUri(user, "password")),
                services => services.AddSubscriber<MyItemPayload, MyItem>(foreign, "vault"), out var exitCode);
            await host.StartAsync(token);
            await TopologyCheckTests.WaitForStopAsync(host);
            await host.StopAsync(token);

            Assert.Equal(1, exitCode());
            var critical = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical);
            Assert.Contains(
                $"binding of queue '{foreign}.vault' to topic exchange '{foreign}' for '{MyItemPayload.WireName}' couldn't be made",
                critical.Message);
        }
    }

    [Fact(Timeout = 90 * 1000)]
    public async Task QueueThatMayNotBeReadStopsTheService()
    {
        var user = $"q{_prefix}";
        await _fixture.AddUserAsync(user, "password", ".*", ".*", $"^({Topic.Replace(".", "\\.")}|dead-letter\\..*)$");

        Assert.Equal(CouldNotCreate($"subscription queue '{Topic}.vault' couldn't be created (the broker answered 403): the service lacks configure or read on it"),
            await StopWithCriticalAsync(user, services =>
            {
                services.AddPublisher<MyItemPayload, MyItem>(Topic);
                services.AddSubscriber<MyItemPayload, MyItem>(Topic, "vault");
            }));
    }

    [Fact(Timeout = 90 * 1000)]
    public async Task DeadLetterQueueThatMayNotBeBoundStopsTheService()
    {
        var user = $"l{_prefix}";
        await _fixture.AddUserAsync(user, "password", ".*", ".*", $"^{Queue.Replace(".", "\\.")}$");

        Assert.Equal(CouldNotCreate($"dead-letter queue 'dead-letter.{Queue}' couldn't be bound to its exchange"),
            await StopWithCriticalAsync(user, RegisterCommandConsumer));
    }

    [Fact(Timeout = 90 * 1000)]
    public async Task CommandQueueThatMayNotBeBoundStopsTheService()
    {
        var user = $"c{_prefix}";
        await _fixture.AddUserAsync(user, "password", ".*", "^dead-letter\\.", ".*");

        Assert.Equal(CouldNotCreate($"binding of command queue '{Queue}' to its exchange couldn't be made"),
            await StopWithCriticalAsync(user, RegisterCommandConsumer));
    }

    [Fact(Timeout = 90 * 1000)]
    public async Task ProvisionedCommandQueueThatMayNotBeBoundIsLeftAsItIs()
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ConnectionFactory { Uri = new Uri(_fixture.GetUri()) };
        await using (var connection = await factory.CreateConnectionAsync(token))
        await using (var channel = await connection.CreateChannelAsync(cancellationToken: token))
        {
            await channel.ExchangeDeclareAsync(Queue, ExchangeType.Direct, durable: true, cancellationToken: token);
            await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false,
                arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" }, cancellationToken: token);
            await channel.QueueBindAsync(Queue, Queue, Queue, cancellationToken: token);
        }
        var user = $"r{_prefix}";
        await _fixture.AddUserAsync(user, "password", "^$", "^$", $"^{Queue.Replace(".", "\\.")}$");

        using var host = TopologyCheckTests.Build(Config(_fixture.GetUri(user, "password")), RegisterCommandConsumer, out var exitCode);
        await host.StartAsync(token);
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information, "already has the topology this service needs");
        await host.StopAsync(token);

        Assert.Null(exitCode());
        var warning = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Warning);
        Assert.Equal(
            $"Provisioning left these as they are, since the service may not change them: binding of command queue '{Queue}' to its exchange.",
            warning.Message);
    }

    [Fact(Timeout = 90 * 1000)]
    public async Task ARawSubscriberWaitsForItsSubscription()
    {
        var token = TestContext.Current.CancellationToken;
        using var host = TopologyCheckTests.Build(Config(), services =>
        {
            services.AddPublisher<MyItemPayload, MyItem>(Topic);
            services.AddSubscriber<MyItemPayload, MyItem>(Topic, "vault");
        }, out _);
        await using var stream = host.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>($"{Topic}/vault")
            .SubscribeAsync(token).GetAsyncEnumerator(token);
        var received = stream.MoveNextAsync().AsTask();

        await host.StartAsync(token);
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information, "Created topology this service needs");
        await host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(MessageBrokerKeys.Publisher<MyItemPayload>(Topic))
            .Publish(new MyItem(1)).SendAsync(token);

        Assert.True(await received);
        await stream.Current.CompleteAsync(token);
        await host.StopAsync(token);
    }

    [Fact(Timeout = 90 * 1000)]
    public async Task MissingQueueTheServiceSendsToIsWarnedAbout()
    {
        var token = TestContext.Current.CancellationToken;
        using var host = TopologyCheckTests.Build(Config(),
            services => services.AddCommandSender<SendMailPayload, SendMail>(Queue), out var exitCode);
        await host.StartAsync(token);
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Warning, "This service sends to");
        await host.StopAsync(token);

        Assert.Null(exitCode());
        var logged = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Category == typeof(TopologyStartupService).FullName);
        Assert.Equal(
            "This service sends to command queues that aren't ready on the message broker: " +
            $"exchange of the command queue '{Queue}' doesn't exist. A send to one fails until its owner creates it and this service has the right to send to it.",
            logged.Message);
    }

    [Fact(Timeout = 90 * 1000)]
    public async Task WhatWasCreatedBeforeStoppingIsLogged()
    {
        var token = TestContext.Current.CancellationToken;
        var user = $"k{_prefix}";
        await _fixture.AddUserAsync(user, "password", $"^{Topic.Replace(".", "\\.")}$", ".*", ".*");

        using var host = TopologyCheckTests.Build(Config(_fixture.GetUri(user, "password")), services =>
        {
            services.AddPublisher<MyItemPayload, MyItem>(Topic);
            services.AddSubscriber<MyItemPayload, MyItem>(Topic, "vault");
        }, out _);
        await host.StartAsync(token);
        await TopologyCheckTests.WaitForStopAsync(host);
        await host.StopAsync(token);

        Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record =>
            record.Message == $"Created topology this service needs on the message broker before stopping: topic exchange '{Topic}'.");
    }

    private void RegisterCommandConsumer(IServiceCollection services)
    {
        services.AddSingleton<RetryDelayTests.DeliveryClock>();
        services.AddCommandConsumer<SendMailPayload, SendMail, RetryDelayTests.AlwaysFailsMailConsumer>(Queue);
    }

    private static string CouldNotCreate(string problems) =>
        $"The service couldn't create topology it needs on the message broker: {problems}. " +
        "If the broker's topology is already provisioned, set AutoProvisionTopology to false; otherwise, give the service the rights to create it. Stopping.";

    private async Task<string> StopWithCriticalAsync(string user, Action<IServiceCollection> register)
    {
        var token = TestContext.Current.CancellationToken;
        using var host = TopologyCheckTests.Build(Config(_fixture.GetUri(user, "password")), register, out var exitCode);
        await host.StartAsync(token);
        await TopologyCheckTests.WaitForStopAsync(host);
        await host.StopAsync(token);

        Assert.Equal(1, exitCode());
        return Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical).Message;
    }

    private static async Task WaitForHealthAsync(SubscriptionReadiness readiness, string? description)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (readiness.Check().Description != description)
        {
            Assert.True(DateTime.UtcNow < deadline, $"Expected \"{description}\"; the check reports \"{readiness.Check().Description}\".");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    private async Task<BasicGetResult?> GetDeadLetteredAsync(string queue)
    {
        var token = TestContext.Current.CancellationToken;
        var factory = new ConnectionFactory { Uri = new Uri(_fixture.GetUri()) };
        await using var connection = await factory.CreateConnectionAsync(token);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: token);
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            if (await channel.BasicGetAsync(queue, autoAck: true, token) is { } result)
            {
                return result;
            }

            await Task.Delay(100, token);
        }
        return null;
    }
}
