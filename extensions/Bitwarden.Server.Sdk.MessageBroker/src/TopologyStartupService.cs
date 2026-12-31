using Azure;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using Bitwarden.Server.Sdk.Environment;
using Bitwarden.Server.Sdk.Infrastructure;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Creates the topology this service registered (<see cref="MessagingOptions.AutoProvisionTopology"/>), or
/// checks that the broker has it (<see cref="MessagingOptions.VerifyTopologyAtStartup"/>). If something
/// can't be created, is missing, or the service isn't allowed to use it, logs what's wrong and stops the
/// service with exit code 1. If the broker can't be reached, keeps retrying.
/// </summary>
/// <remarks>
/// <para>
/// Provisioning creates what is missing and leaves what exists alone, whoever made it. It doesn't
/// create the topics it subscribes to or the queues it sends to, which their owners create; it logs a
/// warning naming each queue it sends to that isn't there. Each consumer waits until its own subscription
/// or command queue is ready.
/// </para>
/// <para>
/// On RabbitMQ, the check does a passive declare of each exchange and queue, which only needs the read or
/// write permission the service already has. Without permission, RabbitMQ refuses whether or not the
/// object exists, so the log says it's missing or not allowed.
/// </para>
/// <para>
/// On Azure Service Bus, the check peeks at the service's own subscriptions and command queues. It can't
/// check topics, or queues the service only sends to, because that needs the Manage right.
/// </para>
/// </remarks>
internal sealed class TopologyStartupService(
    IOptions<MessagingOptions> options,
    IOptions<InfrastructureOptions> infrastructure,
    TopologyGate gate,
    IServiceProvider services,
    IHostApplicationLifetime lifetime,
    ILogger<TopologyStartupService> logger) : BackgroundService
{
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan DuplicateDetectionWindow = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Sets the process exit code; tests replace it so a stopped test host doesn't fail the run.
    /// </summary>
    internal Action<int> SetExitCode { get; set; } = code => Environment.ExitCode = code;

    /// <summary>
    /// Whether a service with these options creates its topology: as set, or when self-hosted. Never with
    /// the in-memory channel, which has none.
    /// </summary>
    internal static bool ShouldProvision(MessagingOptions options, Func<IBitwardenEnvironment> environment) =>
        (options.UsesAzureServiceBus || !string.IsNullOrEmpty(options.RabbitUri))
        && (options.AutoProvisionTopology ?? environment().SelfHosted);

    /// <summary>
    /// Whether any rule admits the family: one with no filter of its own ($Default unchanged), or a
    /// correlation filter on the family property and nothing else.
    /// </summary>
    internal static bool Admits(IReadOnlyCollection<RuleFilter> filters, string family) =>
        filters.Any(filter => filter is TrueRuleFilter) || filters.Contains(FamilyFilter(family));

    internal static CreateTopicOptions TopicOptions(string topic) => new(topic)
    {
        RequiresDuplicateDetection = true,
        DuplicateDetectionHistoryTimeWindow = DuplicateDetectionWindow,
    };

    internal static CreateSubscriptionOptions SubscriptionOptions(string topic, string subscription, int maxDeliveryCount) => new(topic, subscription)
    {
        MaxDeliveryCount = maxDeliveryCount,
        LockDuration = LockDuration,
        DeadLetteringOnMessageExpiration = true,
        EnableDeadLetteringOnFilterEvaluationExceptions = true,
    };

    internal static CreateQueueOptions QueueOptions(string queue, int maxDeliveryCount) => new(queue)
    {
        MaxDeliveryCount = maxDeliveryCount,
        LockDuration = LockDuration,
        DeadLetteringOnMessageExpiration = true,
        RequiresDuplicateDetection = true,
        DuplicateDetectionHistoryTimeWindow = DuplicateDetectionWindow,
    };

    internal static CorrelationRuleFilter FamilyFilter(string family) =>
        new() { ApplicationProperties = { [BrokerProperties.PayloadFamily] = family } };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RunAsync(stoppingToken);

        // A host that is stopping cancels the consumers' wait instead.
        if (!lifetime.ApplicationStopping.IsCancellationRequested)
        {
            gate.Open();
        }
    }

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        var value = options.Value;
        var provision = gate.Provisions;
        if (!provision && !value.VerifyTopologyAtStartup)
        {
            return;
        }

        var expected = ExpectedTopology.From(infrastructure.Value.Requirements);
        // Kept across attempts, so a retry doesn't report what an earlier one created as already there.
        var created = new List<string>();
        Func<CancellationToken, Task<StepResult>>? step = (provision, value.UsesAzureServiceBus) switch
        {
            (true, true) => token => ProvisionAzureServiceBusAsync(expected, value, created, token),
            (true, false) => token => ProvisionRabbitAsync(expected, value, created, token),
            (false, true) => token => CheckAzureServiceBusAsync(expected, token),
            (false, false) when !string.IsNullOrEmpty(value.RabbitUri) => token => CheckRabbitAsync(expected, token),
            _ => null,
        };
        if (step is null || expected.IsEmpty)
        {
            return;
        }

        var action = provision ? "provision" : "check";
        var delay = ResubscribeLoop.InitialDelay;
        while (!stoppingToken.IsCancellationRequested)
        {
            StepResult result;
            try
            {
                result = await step(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (TopologyNotReadyException ex)
            {
                foreach (var source in expected.Sources.Except(ex.Sources))
                {
                    gate.Open(source);
                }

                logger.LogWarning("Couldn't {Action} the message broker's topology yet: {Reason} Trying again in {Delay}.", action, ex.Message, delay);
                if (!await DelayAsync(delay, stoppingToken))
                {
                    return;
                }

                delay = ResubscribeLoop.NextDelay(delay);
                continue;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Couldn't {Action} the message broker's topology yet; trying again in {Delay}.", action, delay);
                if (!await DelayAsync(delay, stoppingToken))
                {
                    return;
                }

                delay = ResubscribeLoop.NextDelay(delay);
                continue;
            }

            if (result.Problems.Count == 0)
            {
                LogSuccess(provision, result, created);
                return;
            }

            if (provision)
            {
                if (created.Count > 0)
                {
                    logger.LogInformation("Created topology this service needs on the message broker before stopping: {Created}.",
                        string.Join("; ", created));
                }

                logger.LogCritical(
                    "The service couldn't create topology it needs on the message broker: {Problems}. " +
                    "If the broker's topology is already provisioned, set AutoProvisionTopology to false; otherwise, give the service the rights to create it. Stopping.",
                    string.Join("; ", result.Problems));
            }
            else
            {
                logger.LogCritical(
                    "The message broker is missing topology this service needs, or the service may not use it: {Problems}. " +
                    "Provision the broker's topology, or set AutoProvisionTopology to true, then start the service again. Stopping.",
                    string.Join("; ", result.Problems));
            }
            SetExitCode(1);
            lifetime.StopApplication();
            return;
        }
    }

    private async Task<bool> DelayAsync(TimeSpan delay, CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(delay, stoppingToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private void LogSuccess(bool provision, StepResult result, List<string> created)
    {
        if (provision)
        {
            if (result.Notes.Count > 0)
            {
                logger.LogWarning("Provisioning left these as they are, since the service may not change them: {Notes}.",
                    string.Join("; ", result.Notes));
            }

            if (result.SentToProblems.Count > 0)
            {
                logger.LogWarning("This service sends to command queues that aren't ready on the message broker: {Queues}. " +
                    "A send to one fails until its owner creates it and this service has the right to send to it.",
                    string.Join("; ", result.SentToProblems));
            }

            if (created.Count > 0)
            {
                logger.LogInformation("Created topology this service needs on the message broker: {Created}.",
                    string.Join("; ", created));
            }
            else if (result.SentToProblems.Count == 0)
            {
                logger.LogInformation("The message broker already has the topology this service needs ({Checked} objects).", result.Checked);
            }

            return;
        }

        if (result.Unchecked.Count == 0)
        {
            logger.LogInformation("The message broker has the topology this service needs ({Checked} objects checked).", result.Checked);
        }
        else if (result.Checked == 0)
        {
            logger.LogInformation("None of this service's topology can be checked on this broker: {Unchecked}.",
                string.Join("; ", result.Unchecked));
        }
        else
        {
            logger.LogInformation("The message broker has the {Checked} objects checked; these can't be checked on this broker: {Unchecked}.",
                result.Checked, string.Join("; ", result.Unchecked));
        }
    }

    /// <summary>
    /// Runs one operation on a channel of its own, since a refused one closes its channel. Returns the
    /// broker's reply code when it refuses (403 not permitted, 404 not found, 406 exists with other
    /// settings), or null when it succeeds.
    /// </summary>
    private static async Task<ushort?> TryAsync(IConnection connection, Func<IChannel, Task> operation, CancellationToken cancellationToken)
    {
        var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        try
        {
            await operation(channel);
            return null;
        }
        catch (OperationInterruptedException ex) when (ex.ShutdownReason?.ReplyCode is 403 or 404 or 406)
        {
            return ex.ShutdownReason.ReplyCode;
        }
        finally
        {
            try
            {
                await channel.DisposeAsync();
            }
            catch (Exception)
            {
                // A channel the broker closed can fail to dispose; nothing on it is worth keeping.
            }
        }
    }

    private async Task<StepResult> CheckRabbitAsync(ExpectedTopology expected, CancellationToken cancellationToken)
    {
        var connection = await services.GetRequiredService<RabbitConnection>().GetConnectionAsync(cancellationToken);

        var objects = new List<(string Label, string Name, bool IsQueue)>();
        objects.AddRange(expected.Topics.Select(topic => ("topic exchange", topic, false)));
        objects.AddRange(expected.Subscriptions.Select(subscription => ("subscription queue", RabbitQueueReceiver.SubscriptionQueueName(subscription.Topic, subscription.Subscription), true)));
        objects.AddRange(expected.CommandQueues.Select(queue => ("command queue", queue, true)));
        objects.AddRange(expected.SentToQueues.Select(SentToExchange));

        return new StepResult(objects.Count, [], await FindRabbitProblemsAsync(connection, objects, cancellationToken));
    }

    private static (string Label, string Name, bool IsQueue) SentToExchange(string queue) => ("exchange of the command queue", queue, false);

    private static async Task<List<string>> FindRabbitProblemsAsync(
        IConnection connection, IEnumerable<(string Label, string Name, bool IsQueue)> objects, CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        foreach (var (label, name, isQueue) in objects)
        {
            var refused = await TryAsync(connection, channel => isQueue
                ? channel.QueueDeclarePassiveAsync(name, cancellationToken)
                : channel.ExchangeDeclarePassiveAsync(name, cancellationToken), cancellationToken);
            if (refused == 404)
            {
                problems.Add($"{label} '{name}' doesn't exist");
            }
            else if (refused is not null)
            {
                problems.Add($"{label} '{name}' is missing or the service may not use it");
            }
        }
        return problems;
    }

    private async Task<StepResult> ProvisionRabbitAsync(ExpectedTopology expected, MessagingOptions value, List<string> created, CancellationToken cancellationToken)
    {
        var connection = await services.GetRequiredService<RabbitConnection>().GetConnectionAsync(cancellationToken);
        var problems = new List<string>();
        var notes = new List<string>();
        var waiting = new List<(string Source, string Reason)>();
        var count = 0;

        Task<ushort?> PassiveAsync(string name, bool isQueue) => TryAsync(connection, channel => isQueue
            ? channel.QueueDeclarePassiveAsync(name, cancellationToken)
            : channel.ExchangeDeclarePassiveAsync(name, cancellationToken), cancellationToken);

        // Refused both ways (403), the service has no right on the object at all, so it couldn't use it if it exists.
        async Task<bool> CreateAsync(string label, string name, ushort? passive, Func<IChannel, Task> declare, string rights = "configure")
        {
            var refused = await TryAsync(connection, declare, cancellationToken);
            switch (refused)
            {
                case null:
                    created.Add($"{label} '{name}'");
                    return true;
                case 406:
                    problems.Add($"{label} '{name}' exists with other settings");
                    return false;
                case 403 when passive == 403:
                    problems.Add($"{label} '{name}' is missing or the service may not use it");
                    return false;
                default:
                    problems.Add($"{label} '{name}' couldn't be created (the broker answered {refused}): the service lacks {rights} on it");
                    return false;
            }
        }

        async Task<bool> EnsureExchangeAsync(string label, string name, string type)
        {
            count++;
            var passive = await PassiveAsync(name, false);
            return passive is null || await CreateAsync(label, name, passive, channel =>
                channel.ExchangeDeclareAsync(name, type, durable: true, cancellationToken: cancellationToken));
        }

        // Arguments rather than policies, which a service can't set over AMQP.
        Task DeclareQueueAsync(IChannel channel, string queue) =>
            channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false,
                arguments: new Dictionary<string, object?>
                {
                    ["x-queue-type"] = "quorum",
                    ["x-delivery-limit"] = value.MaxDeliveryCount - 1,
                    ["x-dead-letter-exchange"] = $"dead-letter.{queue}",
                    ["x-dead-letter-strategy"] = "at-least-once",
                    ["x-overflow"] = "reject-publish",
                },
                cancellationToken: cancellationToken);

        Task<ushort?> BindAsync(string queue, string exchange, string routingKey) =>
            TryAsync(connection, channel => channel.QueueBindAsync(queue, exchange, routingKey, cancellationToken: cancellationToken), cancellationToken);

        // True when created now, false when it was there, null when it can't be used.
        async Task<bool?> EnsureQueueAsync(string label, string queue)
        {
            count++;
            var passive = await PassiveAsync(queue, true);
            if (passive is null)
            {
                return false;
            }

            var deadLetter = $"dead-letter.{queue}";
            if (passive == 404)
            {
                if (!await EnsureExchangeAsync("dead-letter exchange", deadLetter, ExchangeType.Fanout))
                {
                    return null;
                }

                count++;
                var deadLetterPassive = await PassiveAsync(deadLetter, true);
                if (deadLetterPassive is not null && !await CreateAsync("dead-letter queue", deadLetter, deadLetterPassive, channel =>
                        channel.QueueDeclareAsync(deadLetter, durable: true, exclusive: false, autoDelete: false,
                            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" }, cancellationToken: cancellationToken)))
                {
                    return null;
                }

                if (await BindAsync(deadLetter, deadLetter, "") is not null)
                {
                    problems.Add($"dead-letter queue '{deadLetter}' couldn't be bound to its exchange");
                    return null;
                }
            }
            var before = created.Count;
            // Naming a dead-letter exchange in a declare also needs read on the queue.
            var usable = await CreateAsync(label, queue, passive, channel => DeclareQueueAsync(channel, queue), "configure or read");
            return usable ? created.Count > before : null;
        }

        // A refused binding is only a note on a queue someone else made. A queue that can be declared with this
        // service's settings is its own, perhaps left unbound by an earlier start.
        async Task RefusedAsync(bool queueCreated, string queue, string what)
        {
            if (queueCreated || await TryAsync(connection, channel => DeclareQueueAsync(channel, queue), cancellationToken) is null)
            {
                problems.Add($"{what} couldn't be made");
            }
            else
            {
                notes.Add(what);
            }
        }

        // Creating the topics it subscribes to would need the right to configure, and so to delete, another
        // service's exchange.
        foreach (var topic in expected.Topics)
        {
            await EnsureExchangeAsync("topic exchange", topic, ExchangeType.Topic);
        }

        foreach (var (topic, subscription, family) in expected.Subscriptions)
        {
            var queue = RabbitQueueReceiver.SubscriptionQueueName(topic, subscription);
            if (await EnsureQueueAsync("subscription queue", queue) is not { } queueCreated)
            {
                continue;
            }

            var refused = await BindAsync(queue, topic, family);
            if (refused == 404)
            {
                waiting.Add((MessageBrokerKeys.Subscription(topic, subscription), $"topic exchange '{topic}', which its owner creates"));
            }
            else if (refused is not null)
            {
                await RefusedAsync(queueCreated, queue, $"binding of queue '{queue}' to topic exchange '{topic}' for '{family}'");
            }
        }
        foreach (var queue in expected.CommandQueues)
        {
            if (!await EnsureExchangeAsync("command queue exchange", queue, ExchangeType.Direct)
                || await EnsureQueueAsync("command queue", queue) is not { } queueCreated)
            {
                continue;
            }

            if (await BindAsync(queue, queue, queue) is not null)
            {
                await RefusedAsync(queueCreated, queue, $"binding of command queue '{queue}' to its exchange");
            }
        }

        if (problems.Count == 0 && waiting.Count > 0)
        {
            throw new TopologyNotReadyException(waiting);
        }

        if (problems.Count > 0)
        {
            return new StepResult(count, [], problems);
        }

        // The exchange of a queue it also consumes was provisioned above.
        var sentTo = expected.SentToQueues.Except(expected.CommandQueues).Select(SentToExchange).ToList();
        var sentToProblems = await FindRabbitProblemsAsync(connection, sentTo, cancellationToken);
        return new StepResult(count + sentTo.Count, [], []) { Notes = notes, SentToProblems = sentToProblems };
    }

    private async Task<StepResult> CheckAzureServiceBusAsync(ExpectedTopology expected, CancellationToken cancellationToken)
    {
        var client = services.GetRequiredService<AzureServiceBusConnection>().Client;

        var entities = new List<(string Label, Func<ServiceBusReceiver> Open)>();
        foreach (var (topic, subscription, _) in expected.Subscriptions)
        {
            entities.Add(($"subscription '{subscription}' on topic '{topic}'", () => client.CreateReceiver(topic, subscription)));
        }
        foreach (var queue in expected.CommandQueues)
        {
            entities.Add(($"command queue '{queue}'", () => client.CreateReceiver(queue)));
        }

        var problems = new List<string>();
        foreach (var (label, open) in entities)
        {
            await using var receiver = open();
            try
            {
                // A peek takes no lock and changes nothing; it fails if the entity doesn't exist.
                // The Azure SDK doesn't cancel a peek still opening its link: stop waiting, observe its failure.
                var peek = receiver.PeekMessageAsync(cancellationToken: cancellationToken);
                _ = peek.ContinueWith(static failed => _ = failed.Exception, TaskContinuationOptions.OnlyOnFaulted);
                await peek.WaitAsync(cancellationToken);
            }
            catch (ServiceBusException ex) when (ex.Reason == ServiceBusFailureReason.MessagingEntityNotFound)
            {
                problems.Add($"{label} doesn't exist");
            }
            catch (UnauthorizedAccessException)
            {
                problems.Add($"{label} may not be read by the service");
            }
        }
        IReadOnlyList<string> notChecked =
        [
            .. expected.Topics.Select(topic => $"topic '{topic}'"),
            .. expected.SentToQueues.Select(queue => $"command queue '{queue}' (sent to)"),
        ];
        return new StepResult(entities.Count, notChecked, problems);
    }

    private async Task<StepResult> ProvisionAzureServiceBusAsync(ExpectedTopology expected, MessagingOptions value, List<string> created, CancellationToken cancellationToken)
    {
        var admin = services.GetRequiredService<AzureServiceBusConnection>().Administration;
        var problems = new List<string>();
        var waiting = new List<(string Source, string Reason)>();
        var count = 0;

        async Task EnsureAsync(string label, Func<Task> ensureAsync)
        {
            count++;
            try
            {
                await ensureAsync();
            }
            catch (ServiceBusException ex) when (ex.Reason == ServiceBusFailureReason.MessagingEntityAlreadyExists)
            {
                // Another instance created it at the same moment, or a rule already has the family's name.
            }
            catch (UnauthorizedAccessException)
            {
                problems.Add($"{label} couldn't be created: the service lacks the Manage right");
            }
            catch (Exception ex) when (IsRefusal(ex))
            {
                problems.Add($"{label} couldn't be created: {ex.Message}");
            }
        }

        foreach (var topic in expected.Topics)
        {
            await EnsureAsync($"topic '{topic}'", async () =>
            {
                if ((await admin.TopicExistsAsync(topic, cancellationToken)).Value)
                {
                    return;
                }

                await admin.CreateTopicAsync(TopicOptions(topic), cancellationToken);
                created.Add($"topic '{topic}'");
            });
        }
        foreach (var (topic, subscription, family) in expected.Subscriptions)
        {
            var label = $"subscription '{subscription}' on topic '{topic}'";
            await EnsureAsync(label, async () =>
            {
                try
                {
                    if (!(await admin.SubscriptionExistsAsync(topic, subscription, cancellationToken)).Value)
                    {
                        // Its $Default rule, which would admit every family, admits its family alone.
                        await admin.CreateSubscriptionAsync(SubscriptionOptions(topic, subscription, value.MaxDeliveryCount),
                            new CreateRuleOptions(RuleProperties.DefaultRuleName, FamilyFilter(family)), cancellationToken);
                        created.Add(label);
                    }
                }
                catch (ServiceBusException ex) when (ex.Reason == ServiceBusFailureReason.MessagingEntityNotFound)
                {
                    waiting.Add((MessageBrokerKeys.Subscription(topic, subscription), $"topic '{topic}', which its owner creates"));
                    return;
                }

                // No rule admits the family yet when a release has changed it.
                var filters = new List<RuleFilter>();
                await foreach (var rule in admin.GetRulesAsync(topic, subscription, cancellationToken))
                {
                    filters.Add(rule.Filter);
                }

                if (!Admits(filters, family))
                {
                    await admin.CreateRuleAsync(topic, subscription, new CreateRuleOptions(family, FamilyFilter(family)), cancellationToken);
                    created.Add($"rule '{family}' on {label}");
                }
            });
        }
        foreach (var queue in expected.CommandQueues)
        {
            await EnsureAsync($"command queue '{queue}'", async () =>
            {
                if ((await admin.QueueExistsAsync(queue, cancellationToken)).Value)
                {
                    return;
                }

                await admin.CreateQueueAsync(QueueOptions(queue, value.MaxDeliveryCount), cancellationToken);
                created.Add($"command queue '{queue}'");
            });
        }

        if (problems.Count == 0 && waiting.Count > 0)
        {
            throw new TopologyNotReadyException(waiting);
        }

        if (problems.Count > 0)
        {
            return new StepResult(count, [], problems);
        }

        var sentToProblems = new List<string>();
        foreach (var queue in expected.SentToQueues.Except(expected.CommandQueues))
        {
            count++;
            try
            {
                if (!(await admin.QueueExistsAsync(queue, cancellationToken)).Value)
                {
                    sentToProblems.Add($"command queue '{queue}' doesn't exist");
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || IsRefusal(ex))
            {
                sentToProblems.Add($"command queue '{queue}' couldn't be checked: {ex.Message.TrimEnd('.')}");
            }
        }

        return new StepResult(count, [], []) { SentToProblems = sentToProblems };
    }

    // The SDK reports a 400 as an ArgumentException, and a 403 as a full quota or an invalid operation.
    private static bool IsRefusal(Exception ex) => ex is ArgumentException || ex.InnerException is RequestFailedException { Status: 403 };

    /// <param name="Checked">How many objects were checked or provisioned.</param>
    /// <param name="Unchecked">The objects this broker can't check.</param>
    /// <param name="Problems">Each object that is missing, may not be used, or couldn't be created.</param>
    private sealed record StepResult(int Checked, IReadOnlyList<string> Unchecked, IReadOnlyList<string> Problems)
    {
        /// <summary>
        /// What provisioning couldn't change on objects that already exist, left to whoever made them.
        /// </summary>
        public IReadOnlyList<string> Notes { get; init; } = [];

        /// <summary>
        /// Each command queue provisioning found the service can't send to, which its owner creates.
        /// </summary>
        public IReadOnlyList<string> SentToProblems { get; init; } = [];
    }

    /// <summary>
    /// Another service hasn't created its part yet, such as the topic a subscription is on. Retried as an
    /// outage is.
    /// </summary>
    /// <param name="waiting">Each source that isn't ready, and what it waits for. Every other source is ready.</param>
    private sealed class TopologyNotReadyException(IReadOnlyList<(string Source, string Reason)> waiting)
        : Exception($"Waiting for {string.Join("; ", waiting.Select(item => item.Reason).Distinct())}.")
    {
        public IEnumerable<string> Sources => waiting.Select(item => item.Source);
    }
}
