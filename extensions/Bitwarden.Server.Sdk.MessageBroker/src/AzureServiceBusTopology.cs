using System.Runtime.CompilerServices;
using Azure;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Checks or creates a service's topics, subscriptions, rules and queues on Azure Service Bus.
/// </summary>
/// <remarks>
/// The check peeks at the service's own subscriptions and command queues. It can't check topics, or queues
/// the service only sends to, because that needs the Manage right.
/// </remarks>
/// <param name="connection">Built on first use: a malformed connection string makes building it throw.</param>
/// <param name="options">The delivery count for what is created.</param>
internal sealed class AzureServiceBusTopology(Lazy<AzureServiceBusConnection> connection, IOptions<MessagingOptions> options) : IBrokerTopology
{
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan DuplicateDetectionWindow = TimeSpan.FromMinutes(10);

    public async IAsyncEnumerable<TopologyOutcome> CheckAsync(
        ExpectedTopology expected, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var (topic, subscription, _) in expected.Subscriptions)
        {
            yield return await PeekAsync(SubscriptionLabel(topic, subscription), connection.Value.Client.CreateReceiver(topic, subscription), cancellationToken);
        }

        foreach (var queue in expected.CommandQueues)
        {
            yield return await PeekAsync(QueueLabel(queue), connection.Value.Client.CreateReceiver(queue), cancellationToken);
        }

        foreach (var topic in expected.Topics)
        {
            yield return new TopologyOutcome(TopologyStatus.Unchecked, TopicLabel(topic));
        }

        foreach (var queue in expected.SentToQueues)
        {
            yield return new TopologyOutcome(TopologyStatus.Unchecked, $"{QueueLabel(queue)} (sent to)");
        }
    }

    public async IAsyncEnumerable<TopologyOutcome> ProvisionAsync(
        ExpectedTopology expected, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var admin = connection.Value.Administration;

        foreach (var topic in expected.Topics)
        {
            yield return await EnsureAsync(TopicLabel(topic), async () =>
            {
                if ((await admin.TopicExistsAsync(topic, cancellationToken)).Value)
                {
                    return false;
                }

                await admin.CreateTopicAsync(TopicOptions(topic), cancellationToken);
                return true;
            });
        }

        foreach (var (topic, subscription, family) in expected.Subscriptions)
        {
            await foreach (var outcome in EnsureSubscriptionAsync(admin, topic, subscription, family, cancellationToken))
            {
                yield return outcome;
            }
        }

        foreach (var queue in expected.CommandQueues)
        {
            yield return await EnsureAsync(QueueLabel(queue), async () =>
            {
                if ((await admin.QueueExistsAsync(queue, cancellationToken)).Value)
                {
                    return false;
                }

                await admin.CreateQueueAsync(QueueOptions(queue, options.Value.MaxDeliveryCount), cancellationToken);
                return true;
            });
        }
    }

    public async IAsyncEnumerable<TopologyOutcome> CheckSentToAsync(
        IEnumerable<string> queues, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var queue in queues)
        {
            yield return await FindQueueAsync(queue, cancellationToken);
        }
    }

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

    private async IAsyncEnumerable<TopologyOutcome> EnsureSubscriptionAsync(
        ServiceBusAdministrationClient admin, string topic, string subscription, string family, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var label = SubscriptionLabel(topic, subscription);
        var ensured = await EnsureAsync(label, async () =>
        {
            if ((await admin.SubscriptionExistsAsync(topic, subscription, cancellationToken)).Value)
            {
                return false;
            }

            // Its $Default rule, which would admit every family, admits its family alone.
            await admin.CreateSubscriptionAsync(SubscriptionOptions(topic, subscription, options.Value.MaxDeliveryCount),
                new CreateRuleOptions(RuleProperties.DefaultRuleName, FamilyFilter(family)), cancellationToken);
            return true;
        }, new TopologyOutcome(TopologyStatus.Waiting,
            $"{TopicLabel(topic)}, which its owner creates", MessageBrokerKeys.Subscription(topic, subscription)));
        yield return ensured;
        if (ensured.Status is TopologyStatus.Failed or TopologyStatus.Waiting)
        {
            yield break;
        }

        // No rule admits the family yet when a release has changed it.
        var rule = await EnsureAsync(label, async () =>
        {
            var filters = new List<RuleFilter>();
            await foreach (var existing in admin.GetRulesAsync(topic, subscription, cancellationToken))
            {
                filters.Add(existing.Filter);
            }

            if (Admits(filters, family))
            {
                return false;
            }

            await admin.CreateRuleAsync(topic, subscription, new CreateRuleOptions(family, FamilyFilter(family)), cancellationToken);
            return true;
        });
        if (rule.Status == TopologyStatus.Created)
        {
            yield return rule with { Description = $"rule '{family}' on {label}" };
        }
        else if (rule.Status != TopologyStatus.Ready)
        {
            yield return rule;
        }
    }

    /// <param name="label">The object, as an outcome names it.</param>
    /// <param name="createAsync">Creates the object if it is missing, and returns whether it did.</param>
    /// <param name="notFound">The outcome when something the object belongs to doesn't exist, if it belongs to anything.</param>
    private static async Task<TopologyOutcome> EnsureAsync(string label, Func<Task<bool>> createAsync, TopologyOutcome? notFound = null)
    {
        try
        {
            return new TopologyOutcome(await createAsync() ? TopologyStatus.Created : TopologyStatus.Ready, label);
        }
        catch (ServiceBusException ex) when (ex.Reason == ServiceBusFailureReason.MessagingEntityAlreadyExists)
        {
            // Another instance created it at the same moment, or a rule already has the family's name.
            return new TopologyOutcome(TopologyStatus.Ready, label);
        }
        catch (ServiceBusException ex) when (notFound is not null && ex.Reason == ServiceBusFailureReason.MessagingEntityNotFound)
        {
            return notFound;
        }
        catch (UnauthorizedAccessException)
        {
            return new TopologyOutcome(TopologyStatus.Failed, $"{label} couldn't be created: the service lacks the Manage right");
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            return new TopologyOutcome(TopologyStatus.Failed, $"{label} couldn't be created: {ex.Message}");
        }
    }

    private static async Task<TopologyOutcome> PeekAsync(string label, ServiceBusReceiver receiver, CancellationToken cancellationToken)
    {
        await using (receiver)
        {
            try
            {
                // A peek takes no lock and changes nothing; it fails if the entity doesn't exist.
                // The Azure SDK doesn't cancel a peek still opening its link: stop waiting, observe its failure.
                var peek = receiver.PeekMessageAsync(cancellationToken: cancellationToken);
                _ = peek.ContinueWith(static failed => _ = failed.Exception, TaskContinuationOptions.OnlyOnFaulted);
                await peek.WaitAsync(cancellationToken);
                return new TopologyOutcome(TopologyStatus.Ready, label);
            }
            catch (ServiceBusException ex) when (ex.Reason == ServiceBusFailureReason.MessagingEntityNotFound)
            {
                return new TopologyOutcome(TopologyStatus.Failed, $"{label} doesn't exist");
            }
            catch (UnauthorizedAccessException)
            {
                return new TopologyOutcome(TopologyStatus.Failed, $"{label} may not be read by the service");
            }
        }
    }

    private async Task<TopologyOutcome> FindQueueAsync(string queue, CancellationToken cancellationToken)
    {
        var label = QueueLabel(queue);
        try
        {
            return (await connection.Value.Administration.QueueExistsAsync(queue, cancellationToken)).Value
                ? new TopologyOutcome(TopologyStatus.Ready, label)
                : new TopologyOutcome(TopologyStatus.Failed, $"{label} doesn't exist");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || IsRefusal(ex))
        {
            return new TopologyOutcome(TopologyStatus.Failed, $"{label} couldn't be checked: {ex.Message.TrimEnd('.')}");
        }
    }

    // The SDK reports a 400 as an ArgumentException, and a 403 as a full quota or an invalid operation.
    private static bool IsRefusal(Exception ex) => ex is ArgumentException || ex.InnerException is RequestFailedException { Status: 403 };

    private static string TopicLabel(string topic) => $"topic '{topic}'";

    private static string SubscriptionLabel(string topic, string subscription) => $"subscription '{subscription}' on topic '{topic}'";

    private static string QueueLabel(string queue) => $"command queue '{queue}'";
}
