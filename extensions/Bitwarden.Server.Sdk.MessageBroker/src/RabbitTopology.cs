using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Checks or creates a service's exchanges, queues and bindings on RabbitMQ.
/// </summary>
/// <remarks>
/// The check does a passive declare of each exchange and queue, which only needs the read or write
/// permission the service already has. Without permission, RabbitMQ refuses whether or not the object
/// exists, so the outcome says it's missing or not allowed.
/// </remarks>
internal sealed class RabbitTopology(RabbitConnection rabbit, IOptions<MessagingOptions> options) : IBrokerTopology
{
    public async IAsyncEnumerable<TopologyOutcome> CheckAsync(
        ExpectedTopology expected, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var connection = await rabbit.GetConnectionAsync(cancellationToken);

        foreach (var topic in expected.Topics)
        {
            yield return await FindAsync(connection, "topic exchange", topic, false, cancellationToken);
        }

        foreach (var (topic, subscription, _) in expected.Subscriptions)
        {
            yield return await FindAsync(connection, "subscription queue", RabbitQueueReceiver.SubscriptionQueueName(topic, subscription), true, cancellationToken);
        }

        foreach (var queue in expected.CommandQueues)
        {
            yield return await FindAsync(connection, "command queue", queue, true, cancellationToken);
        }

        await foreach (var outcome in CheckSentToAsync(expected.SentToQueues, cancellationToken))
        {
            yield return outcome;
        }
    }

    public async IAsyncEnumerable<TopologyOutcome> CheckSentToAsync(
        IEnumerable<string> queues, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var connection = await rabbit.GetConnectionAsync(cancellationToken);

        foreach (var queue in queues)
        {
            yield return await FindAsync(connection, "exchange of the command queue", queue, false, cancellationToken);
        }
    }

    public async IAsyncEnumerable<TopologyOutcome> ProvisionAsync(
        ExpectedTopology expected, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var connection = await rabbit.GetConnectionAsync(cancellationToken);

        // Creating the topics it subscribes to would need the right to configure, and so to delete, another
        // service's exchange.
        foreach (var topic in expected.Topics)
        {
            yield return await EnsureExchangeAsync(connection, "topic exchange", topic, ExchangeType.Topic, cancellationToken);
        }

        foreach (var (topic, subscription, family) in expected.Subscriptions)
        {
            await foreach (var outcome in EnsureSubscriptionAsync(connection, topic, subscription, family, cancellationToken))
            {
                yield return outcome;
            }
        }

        foreach (var queue in expected.CommandQueues)
        {
            await foreach (var outcome in EnsureCommandQueueAsync(connection, queue, cancellationToken))
            {
                yield return outcome;
            }
        }
    }

    private async IAsyncEnumerable<TopologyOutcome> EnsureSubscriptionAsync(
        IConnection connection, string topic, string subscription, string family, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var queue = RabbitQueueReceiver.SubscriptionQueueName(topic, subscription);
        var status = TopologyStatus.Failed;
        await foreach (var outcome in EnsureQueueAsync(connection, "subscription queue", queue, cancellationToken))
        {
            status = outcome.Status;
            yield return outcome;
        }

        if (status == TopologyStatus.Failed)
        {
            yield break;
        }

        var refused = await BindAsync(connection, queue, topic, family, cancellationToken);
        if (refused == 404)
        {
            yield return new TopologyOutcome(TopologyStatus.Waiting,
                $"topic exchange '{topic}', which its owner creates", MessageBrokerKeys.Subscription(topic, subscription));
        }
        else if (refused is not null)
        {
            yield return await BindingRefusedAsync(connection, status, queue,
                $"binding of queue '{queue}' to topic exchange '{topic}' for '{family}'", cancellationToken);
        }
    }

    private async IAsyncEnumerable<TopologyOutcome> EnsureCommandQueueAsync(
        IConnection connection, string queue, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var exchange = await EnsureExchangeAsync(connection, "command queue exchange", queue, ExchangeType.Direct, cancellationToken);
        yield return exchange;
        if (exchange.Status == TopologyStatus.Failed)
        {
            yield break;
        }

        var status = TopologyStatus.Failed;
        await foreach (var outcome in EnsureQueueAsync(connection, "command queue", queue, cancellationToken))
        {
            status = outcome.Status;
            yield return outcome;
        }

        if (status != TopologyStatus.Failed && await BindAsync(connection, queue, queue, queue, cancellationToken) is not null)
        {
            yield return await BindingRefusedAsync(connection, status, queue, $"binding of command queue '{queue}' to its exchange", cancellationToken);
        }
    }

    /// <summary>
    /// Creates the queue, and its dead-letter exchange and queue first, if it is missing. The last outcome
    /// is the queue's, or that of the part that failed.
    /// </summary>
    private async IAsyncEnumerable<TopologyOutcome> EnsureQueueAsync(
        IConnection connection, string label, string queue, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var passive = await PassiveAsync(connection, queue, true, cancellationToken);
        if (passive is null)
        {
            yield return Ready(label, queue);
            yield break;
        }

        if (passive == 404)
        {
            var deadLetter = DeadLetterName(queue);
            var exchange = await EnsureExchangeAsync(connection, "dead-letter exchange", deadLetter, ExchangeType.Fanout, cancellationToken);
            yield return exchange;
            if (exchange.Status == TopologyStatus.Failed)
            {
                yield break;
            }

            var deadLetterPassive = await PassiveAsync(connection, deadLetter, true, cancellationToken);
            var deadLetterQueue = deadLetterPassive is null
                ? Ready("dead-letter queue", deadLetter)
                : await CreateAsync(connection, "dead-letter queue", deadLetter, deadLetterPassive, channel =>
                    channel.QueueDeclareAsync(deadLetter, durable: true, exclusive: false, autoDelete: false,
                        arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" }, cancellationToken: cancellationToken), cancellationToken);
            yield return deadLetterQueue;
            if (deadLetterQueue.Status == TopologyStatus.Failed)
            {
                yield break;
            }

            if (await BindAsync(connection, deadLetter, deadLetter, "", cancellationToken) is not null)
            {
                yield return new TopologyOutcome(TopologyStatus.Failed, $"dead-letter queue '{deadLetter}' couldn't be bound to its exchange");
                yield break;
            }
        }

        // Naming a dead-letter exchange in a declare also needs read on the queue.
        yield return await CreateAsync(connection, label, queue, passive,
            channel => DeclareQueueAsync(channel, queue, cancellationToken), cancellationToken, "configure or read");
    }

    private static async Task<TopologyOutcome> EnsureExchangeAsync(
        IConnection connection, string label, string name, string type, CancellationToken cancellationToken)
    {
        var passive = await PassiveAsync(connection, name, false, cancellationToken);
        return passive is null
            ? Ready(label, name)
            : await CreateAsync(connection, label, name, passive, channel =>
                channel.ExchangeDeclareAsync(name, type, durable: true, cancellationToken: cancellationToken), cancellationToken);
    }

    // Refused both ways (403), the service has no right on the object at all, so it couldn't use it if it exists.
    private static async Task<TopologyOutcome> CreateAsync(
        IConnection connection, string label, string name, ushort? passive, Func<IChannel, Task> declare,
        CancellationToken cancellationToken, string rights = "configure") =>
        await TryAsync(connection, declare, cancellationToken) switch
        {
            null => new(TopologyStatus.Created, $"{label} '{name}'"),
            406 => new(TopologyStatus.Failed, $"{label} '{name}' exists with other settings"),
            403 when passive == 403 => new(TopologyStatus.Failed, $"{label} '{name}' is missing or the service may not use it"),
            var refused => new(TopologyStatus.Failed, $"{label} '{name}' couldn't be created (the broker answered {refused}): the service lacks {rights} on it"),
        };

    /// <summary>
    /// A refused binding is left as it is on a queue someone else made. A queue that can be declared with
    /// this service's settings is its own, perhaps left unbound by an earlier start.
    /// </summary>
    private async Task<TopologyOutcome> BindingRefusedAsync(
        IConnection connection, TopologyStatus queueStatus, string queue, string binding, CancellationToken cancellationToken)
    {
        var isOwn = queueStatus == TopologyStatus.Created
            || await TryAsync(connection, channel => DeclareQueueAsync(channel, queue, cancellationToken), cancellationToken) is null;
        return isOwn
            ? new TopologyOutcome(TopologyStatus.Failed, $"{binding} couldn't be made")
            : new TopologyOutcome(TopologyStatus.LeftAsIs, binding);
    }

    // Arguments rather than policies, which a service can't set over AMQP.
    private Task DeclareQueueAsync(IChannel channel, string queue, CancellationToken cancellationToken) =>
        channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-delivery-limit"] = options.Value.MaxDeliveryCount - 1,
                ["x-dead-letter-exchange"] = DeadLetterName(queue),
                ["x-dead-letter-strategy"] = "at-least-once",
                ["x-overflow"] = "reject-publish",
            },
            cancellationToken: cancellationToken);

    private static Task<ushort?> BindAsync(
        IConnection connection, string queue, string exchange, string routingKey, CancellationToken cancellationToken) =>
        TryAsync(connection, channel => channel.QueueBindAsync(queue, exchange, routingKey, cancellationToken: cancellationToken), cancellationToken);

    private static async Task<TopologyOutcome> FindAsync(
        IConnection connection, string label, string name, bool isQueue, CancellationToken cancellationToken) =>
        await PassiveAsync(connection, name, isQueue, cancellationToken) switch
        {
            null => Ready(label, name),
            404 => new(TopologyStatus.Failed, $"{label} '{name}' doesn't exist"),
            _ => new(TopologyStatus.Failed, $"{label} '{name}' is missing or the service may not use it"),
        };

    private static Task<ushort?> PassiveAsync(IConnection connection, string name, bool isQueue, CancellationToken cancellationToken) =>
        TryAsync(connection, channel => isQueue
            ? channel.QueueDeclarePassiveAsync(name, cancellationToken)
            : channel.ExchangeDeclarePassiveAsync(name, cancellationToken), cancellationToken);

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

    private static TopologyOutcome Ready(string label, string name) => new(TopologyStatus.Ready, $"{label} '{name}'");

    private static string DeadLetterName(string queue) => $"dead-letter.{queue}";
}
