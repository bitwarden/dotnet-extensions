using Azure;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

// The emulator has no management endpoint (see AzureServiceBusFixture), so a stand-in namespace answers instead.
public class AzureServiceBusTopologyProvisioningTests
{
    private const string Subscription = "subscription 'vault' on topic 'user.events'";

    private readonly StandInNamespace _namespace = new();

    [Fact(Timeout = 30 * 1000)]
    public async Task AServiceCreatesWhatIsMissing()
    {
        _namespace.Topics.Add("user.events");

        var (exitCode, log) = await ProvisionAsync();

        Assert.Null(exitCode);
        Assert.Equal(
            $"Created topology this service needs on the message broker: topic 'vault.events'; {Subscription}; " +
            "command queue 'vault.commands'.",
            log);
        Assert.Contains("vault.events", _namespace.Topics);
        Assert.Contains("vault.commands", _namespace.Queues);
        var rule = Assert.Single(_namespace.Rules);
        Assert.Equal(RuleProperties.DefaultRuleName, rule.Name);
        Assert.Equal(AzureServiceBusTopology.FamilyFilter(UserDeletedPayload.WireName), rule.Filter);
    }

    [Fact(Timeout = 30 * 1000)]
    public async Task AServiceLeavesWhatExistsAlone()
    {
        AddAll(new TrueRuleFilter());

        var (exitCode, log) = await ProvisionAsync();

        Assert.Null(exitCode);
        Assert.Equal("The message broker already has the topology this service needs (3 objects).", log);
        Assert.IsType<TrueRuleFilter>(Assert.Single(_namespace.Rules).Filter);
    }

    [Fact(Timeout = 30 * 1000)]
    public async Task AnExistingSubscriptionGainsARuleForAFamilyNoneAdmits()
    {
        AddAll(AzureServiceBusTopology.FamilyFilter("user.other"));

        var (exitCode, log) = await ProvisionAsync();

        Assert.Null(exitCode);
        Assert.Equal(
            $"Created topology this service needs on the message broker: rule '{UserDeletedPayload.WireName}' on {Subscription}.",
            log);
        Assert.Equal(
            [AzureServiceBusTopology.FamilyFilter("user.other"), AzureServiceBusTopology.FamilyFilter(UserDeletedPayload.WireName)],
            _namespace.Rules.Select(rule => rule.Filter));
    }

    [Fact(Timeout = 30 * 1000)]
    public async Task AnotherInstanceCreatingATopicFirstCountsAsFound()
    {
        AddAll(new TrueRuleFilter());
        _namespace.HiddenTopic = "vault.events";

        var (exitCode, log) = await ProvisionAsync();

        Assert.Null(exitCode);
        Assert.Equal("The message broker already has the topology this service needs (3 objects).", log);
    }

    [Fact(Timeout = 30 * 1000)]
    public async Task AServiceWithoutTheManageRightStopsAndNamesWhatItCouldNotCreate()
    {
        _namespace.Failure = new UnauthorizedAccessException("Manage claim required.");

        using var host = Build(out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);
        await TopologyCheckTests.WaitForStopAsync(host);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, exitCode());
        var critical = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical);
        Assert.Equal(
            "The service couldn't create topology it needs on the message broker: " +
            "topic 'vault.events' couldn't be created: the service lacks the Manage right; " +
            $"{Subscription} couldn't be created: the service lacks the Manage right; " +
            "command queue 'vault.commands' couldn't be created: the service lacks the Manage right. " +
            "If the broker's topology is already provisioned, set AutoProvisionTopology to false; otherwise, give the service the rights to create it. Stopping.",
            critical.Message);
    }

    [Fact(Timeout = 30 * 1000)]
    public Task ARequestAzureForbidsStopsTheService() => AssertStopsAsync(
        new ServiceBusException("No room.", ServiceBusFailureReason.QuotaExceeded, innerException: new RequestFailedException(403, "No room.")));

    [Fact(Timeout = 30 * 1000)]
    public Task AnOperationAzureForbidsStopsTheService() => AssertStopsAsync(
        new InvalidOperationException("Not on this tier.", new RequestFailedException(403, "Not on this tier.")));

    [Fact(Timeout = 30 * 1000)]
    public Task ARequestAzureFindsInvalidStopsTheService() => AssertStopsAsync(
        new ArgumentException("Bad name.", new RequestFailedException(400, "Bad name.")));

    [Fact(Timeout = 30 * 1000)]
    public async Task ABusyNamespaceIsTriedAgain()
    {
        _namespace.Failure = new ServiceBusException("Busy.", ServiceBusFailureReason.ServiceBusy, innerException: new RequestFailedException(503, "Busy."));

        using var host = Build(out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Warning, "Couldn't provision the message broker's topology yet; trying again in 00:00:01.");
        AddAll(new TrueRuleFilter());
        _namespace.Failure = null;
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information, "already has the topology this service needs");
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Null(exitCode());
    }

    [Fact(Timeout = 30 * 1000)]
    public async Task WhatWasCreatedBeforeAnAttemptFailsIsStillLogged()
    {
        _namespace.Topics.Add("user.events");
        _namespace.RulesFailure = new ServiceBusException("Busy.", ServiceBusFailureReason.ServiceBusy);

        using var host = Build(out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Warning, "Couldn't provision the message broker's topology yet; trying again in 00:00:01.");
        _namespace.RulesFailure = null;
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information,
            $"Created topology this service needs on the message broker: topic 'vault.events'; {Subscription}; command queue 'vault.commands'.");
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Null(exitCode());
    }

    [Fact(Timeout = 30 * 1000)]
    public async Task ASubscriptionAnotherInstanceCreatedFirstGainsARuleForAFamilyNoneAdmits()
    {
        AddAll(AzureServiceBusTopology.FamilyFilter("user.other"));
        _namespace.HidesSubscription = true;

        var (exitCode, log) = await ProvisionAsync();

        Assert.Null(exitCode);
        Assert.Equal(
            $"Created topology this service needs on the message broker: rule '{UserDeletedPayload.WireName}' on {Subscription}.",
            log);
    }

    [Fact(Timeout = 30 * 1000)]
    public async Task ASubscriberWaitsForItsTopicsOwner()
    {
        using var host = Build(out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Warning,
            "Couldn't provision the message broker's topology yet: Waiting for topic 'user.events', which its owner creates.");
        Assert.DoesNotContain("user.events", _namespace.Topics);

        _namespace.Topics.Add("user.events");
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information,
            $"Created topology this service needs on the message broker: topic 'vault.events'; command queue 'vault.commands'; {Subscription}.");
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Null(exitCode());
    }

    [Fact(Timeout = 30 * 1000)]
    public async Task AMissingTopicHoldsBackOnlyItsOwnSubscription()
    {
        using var host = Build(out _);
        var gate = host.Services.GetRequiredService<TopologyGate>();
        var subscription = gate.WaitAsync("user.events/vault", TestContext.Current.CancellationToken);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await gate.WaitAsync("vault.commands", TestContext.Current.CancellationToken);
        Assert.False(subscription.IsCompleted);

        _namespace.Topics.Add("user.events");
        await subscription;
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = 30 * 1000)]
    public async Task RuleAlreadyNamedForTheFamilyIsValid()
    {
        AddAll(new SqlRuleFilter($"\"x-bw-payload-family\" = '{UserDeletedPayload.WireName}'"), UserDeletedPayload.WireName);

        var (exitCode, log) = await ProvisionAsync();

        Assert.Null(exitCode);
        Assert.Equal("The message broker already has the topology this service needs (3 objects).", log);
        Assert.IsType<SqlRuleFilter>(Assert.Single(_namespace.Rules).Filter);
    }

    [Fact(Timeout = 30 * 1000)]
    public Task MissingQueueTheServiceSendsToIsWarnedAbout() => AssertWarnsAboutSentToQueueAsync(null, "doesn't exist");

    [Fact(Timeout = 30 * 1000)]
    public Task QueueTheServiceSendsToButMayNotManageIsWarnedAbout() => AssertWarnsAboutSentToQueueAsync(
        new UnauthorizedAccessException("Manage claim required."), "couldn't be checked: Manage claim required");

    [Fact(Timeout = 30 * 1000)]
    public Task QueueTheServiceSendsToWithAnInvalidNameIsWarnedAbout() => AssertWarnsAboutSentToQueueAsync(
        new ArgumentException("Bad name."), "couldn't be checked: Bad name");

    private async Task AssertWarnsAboutSentToQueueAsync(Exception? failure, string reason)
    {
        AddAll(new TrueRuleFilter());
        _namespace.SentToQueueFailure = failure;

        using var host = Build(out var exitCode, services => services.AddCommandSender<SendMailPayload, SendMail>(StandInNamespace.SentToQueue));
        await host.StartAsync(TestContext.Current.CancellationToken);
        await host.Services.GetRequiredService<TopologyGate>().WaitAsync("user.events/vault", TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Null(exitCode());
        var logged = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Category == typeof(TopologyStartupService).FullName);
        Assert.Equal(LogLevel.Warning, logged.Level);
        Assert.Equal(
            $"This service sends to command queues that aren't ready on the message broker: command queue '{StandInNamespace.SentToQueue}' {reason}. " +
            "A send to one fails until its owner creates it and this service has the right to send to it.",
            logged.Message);
    }

    private async Task AssertStopsAsync(Exception failure)
    {
        _namespace.Failure = failure;

        using var host = Build(out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);
        await TopologyCheckTests.WaitForStopAsync(host);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, exitCode());
        var critical = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical);
        Assert.Equal(
            "The service couldn't create topology it needs on the message broker: " +
            $"topic 'vault.events' couldn't be created: {failure.Message}; " +
            $"{Subscription} couldn't be created: {failure.Message}; " +
            $"command queue 'vault.commands' couldn't be created: {failure.Message}. " +
            "If the broker's topology is already provisioned, set AutoProvisionTopology to false; otherwise, give the service the rights to create it. Stopping.",
            critical.Message);
    }

    private void AddAll(RuleFilter filter, string rule = "existing")
    {
        _namespace.Topics.UnionWith(["user.events", "vault.events"]);
        _namespace.Queues.Add("vault.commands");
        _namespace.HasSubscription = true;
        _namespace.Rules.Add(ServiceBusModelFactory.RuleProperties(rule, filter));
    }

    private IHost Build(out Func<int?> exitCode, Action<IServiceCollection>? configure = null) => TopologyCheckTests.Build(
        new()
        {
            ["AzureServiceBusConnectionString"] = "Endpoint=sb://unused/;SharedAccessKeyName=n;SharedAccessKey=k",
            ["AutoProvisionTopology"] = "true",
        },
        services =>
        {
            services.AddSingleton(new AzureServiceBusConnection(new UnusedClient(), _namespace));
            services.AddPublisher<UserCreatedPayload, UserCreated>("vault.events");
            services.AddSubscriber<UserDeletedPayload, UserDeleted>("user.events", "vault");
            MessagingRequirements.DeclareCommandConsumer(services, "vault.commands", SendPushPayload.WireName);
            configure?.Invoke(services);
        },
        out exitCode);

    private async Task<(int? ExitCode, string Log)> ProvisionAsync()
    {
        using var host = Build(out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);
        await TopologyCheckTests.WaitForLogAsync(host, LogLevel.Information, "topology this service needs");
        await host.StopAsync(TestContext.Current.CancellationToken);

        var log = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Message.Contains("topology this service needs"));
        return (exitCode(), log.Message);
    }

    private sealed class UnusedClient : ServiceBusClient
    {
        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StandInNamespace : ServiceBusAdministrationClient
    {
        public const string SentToQueue = "mail.commands";

        public HashSet<string> Topics { get; } = [];

        public HashSet<string> Queues { get; } = [];

        public List<RuleProperties> Rules { get; } = [];

        public bool HasSubscription { get; set; }

        // Reported missing though it exists, as when another instance creates it after this one looked.
        public string? HiddenTopic { get; set; }

        // As HiddenTopic, for the subscription.
        public bool HidesSubscription { get; set; }

        public Exception? SentToQueueFailure { get; set; }

        public Exception? RulesFailure { get; set; }

        public Exception? Failure { get; set; }

        public override Task<Response<bool>> TopicExistsAsync(string name, CancellationToken cancellationToken = default) =>
            Answer(Topics.Contains(name) && name != HiddenTopic);

        public override Task<Response<TopicProperties>> CreateTopicAsync(CreateTopicOptions options, CancellationToken cancellationToken = default)
        {
            if (!Topics.Add(options.Name))
            {
                throw new ServiceBusException("Exists.", ServiceBusFailureReason.MessagingEntityAlreadyExists);
            }

            return Answer<TopicProperties>(null!);
        }

        public override Task<Response<bool>> SubscriptionExistsAsync(string topicName, string subscriptionName, CancellationToken cancellationToken = default) =>
            Answer(HasSubscription && !HidesSubscription);

        public override Task<Response<SubscriptionProperties>> CreateSubscriptionAsync(
            CreateSubscriptionOptions options, CreateRuleOptions rule, CancellationToken cancellationToken = default)
        {
            if (!Topics.Contains(options.TopicName))
            {
                throw new ServiceBusException("Not found.", ServiceBusFailureReason.MessagingEntityNotFound);
            }

            if (HasSubscription)
            {
                throw new ServiceBusException("Exists.", ServiceBusFailureReason.MessagingEntityAlreadyExists);
            }

            HasSubscription = true;
            Rules.Add(ServiceBusModelFactory.RuleProperties(rule.Name, rule.Filter));
            return Answer<SubscriptionProperties>(null!);
        }

        public override AsyncPageable<RuleProperties> GetRulesAsync(string topicName, string subscriptionName, CancellationToken cancellationToken = default) =>
            RulesFailure is not null ? throw RulesFailure : AsyncPageable<RuleProperties>.FromPages([Page<RuleProperties>.FromValues([.. Rules], null, null!)]);

        public override Task<Response<RuleProperties>> CreateRuleAsync(
            string topicName, string subscriptionName, CreateRuleOptions options, CancellationToken cancellationToken = default)
        {
            if (Rules.Any(rule => rule.Name == options.Name))
            {
                throw new ServiceBusException("Exists.", ServiceBusFailureReason.MessagingEntityAlreadyExists);
            }

            Rules.Add(ServiceBusModelFactory.RuleProperties(options.Name, options.Filter));
            return Answer<RuleProperties>(null!);
        }

        public override Task<Response<bool>> QueueExistsAsync(string name, CancellationToken cancellationToken = default) =>
            name == SentToQueue && SentToQueueFailure is not null ? throw SentToQueueFailure : Answer(Queues.Contains(name));

        public override Task<Response<QueueProperties>> CreateQueueAsync(CreateQueueOptions options, CancellationToken cancellationToken = default)
        {
            Queues.Add(options.Name);
            return Answer<QueueProperties>(null!);
        }

        private Task<Response<T>> Answer<T>(T value) => Failure is null
            ? Task.FromResult(Response.FromValue(value, null!))
            : throw Failure;
    }
}
