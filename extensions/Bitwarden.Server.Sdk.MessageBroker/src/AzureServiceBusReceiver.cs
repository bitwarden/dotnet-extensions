using System.Runtime.CompilerServices;
using Azure.Messaging.ServiceBus;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Receives every message on one Azure Service Bus queue or topic subscription.
/// </summary>
internal sealed class AzureServiceBusReceiver : IMessageReceiver
{
    private static readonly TimeSpan AbandonOnCloseTimeout = TimeSpan.FromSeconds(5);

    private readonly AzureServiceBusConnection _connection;
    private readonly string _entityName;
    private readonly string? _subscriptionName;
    private readonly TimeSpan _maxLockRenewal;

    /// <param name="connection">The shared Azure Service Bus connection.</param>
    /// <param name="entityName">The command queue, or the topic when <paramref name="subscriptionName"/> is set.</param>
    /// <param name="subscriptionName">The topic subscription to receive from, or null for a queue.</param>
    /// <param name="maxLockRenewal">How long to keep renewing a received message's lock while it is handled.</param>
    public AzureServiceBusReceiver(AzureServiceBusConnection connection, string entityName, string? subscriptionName, TimeSpan maxLockRenewal)
    {
        _maxLockRenewal = maxLockRenewal;
        _connection = connection;
        _entityName = entityName;
        _subscriptionName = subscriptionName;
    }

    public async IAsyncEnumerable<ReceivedMessage> ReceiveAsync(Action onSubscribed, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ServiceBusReceiver receiver;
        try
        {
            var options = new ServiceBusReceiverOptions { ReceiveMode = ServiceBusReceiveMode.PeekLock };
            receiver = _subscriptionName is null
                ? _connection.Client.CreateReceiver(_entityName, options)
                : _connection.Client.CreateReceiver(_entityName, _subscriptionName, options);
        }
        catch (ObjectDisposedException) when (_connection.IsClosing)
        {
            yield break;
        }

        await using var receiverLifetime = receiver;

        using var stopWaiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _connection.Closed);

        // A receive on a quiet queue or subscription waits for a message, so a successful peek signals subscribed.
        var subscribed = false;
        try
        {
            var peek = receiver.PeekMessageAsync(cancellationToken: cancellationToken);
            _ = peek.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            await peek.WaitAsync(stopWaiting.Token);
            subscribed = true;
        }
        catch (Exception ex) when (
            (ex is OperationCanceledException or ObjectDisposedException or ServiceBusException)
            && _connection.IsClosing
            && !cancellationToken.IsCancellationRequested)
        {
            // The connection closed while the link was opening: a shutdown.
        }
        catch (ServiceBusException ex)
        {
            throw new BrokerDisconnectedException(_entityName, ex);
        }

        if (!subscribed)
        {
            yield break;
        }

        onSubscribed();

        // Closing a receiver keeps its locks until they expire, so the message in hand is abandoned
        // before closing: like a RabbitMQ channel, stopping hands it straight back to the queue.
        ServiceBusReceivedMessage? unsettled = null;
        AzureServiceBusLockRenewal? renewing = null;
        void Settled(ServiceBusReceivedMessage message) => Interlocked.CompareExchange(ref unsettled, null, message);

        try
        {
            while (!cancellationToken.IsCancellationRequested && !_connection.IsClosing)
            {
                // One message at a time, so stopping leaves at most one unsettled.
                IReadOnlyList<ServiceBusReceivedMessage> received;
                try
                {
                    // The Azure SDK doesn't cancel a receive still opening its link: stop waiting, observe its failure.
                    var receive = receiver.ReceiveMessagesAsync(maxMessages: 1, cancellationToken: cancellationToken);
                    _ = receive.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    received = await receive.WaitAsync(stopWaiting.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or ServiceBusException
                                           && _connection.IsClosing
                                           && !cancellationToken.IsCancellationRequested)
                {
                    // A shutdown, whatever the Azure SDK surfaced.
                    break;
                }
                catch (ServiceBusException ex)
                {
                    throw new BrokerDisconnectedException(_entityName, ex);
                }

                foreach (var sbMessage in received)
                {
                    var lockRenewal = new AzureServiceBusLockRenewal(receiver, sbMessage, _maxLockRenewal);
                    unsettled = sbMessage;
                    renewing = lockRenewal;
                    yield return new ReceivedMessage
                    {
                        Body = sbMessage.Body.ToMemory(),
                        FamilyWireName = sbMessage.ApplicationProperties.TryGetValue(BrokerProperties.PayloadFamily, out var family)
                            ? family as string
                            : null,
                        MessageId = sbMessage.MessageId,
                        TraceParent = sbMessage.ApplicationProperties.TryGetValue(BrokerProperties.TraceParent, out var tp)
                            ? tp as string
                            : null,
                        DeliveryCount = sbMessage.DeliveryCount,
                        CompleteAsync = async ct =>
                        {
                            await lockRenewal.StopAsync();
                            await receiver.CompleteMessageAsync(sbMessage, ct);
                            Settled(sbMessage);
                        },
                        // A closed receiver abandoned the message it held, which is the same as requeuing.
                        RequeueAsync = async ct =>
                        {
                            await lockRenewal.StopAsync();
                            if (!receiver.IsClosed)
                            {
                                await receiver.AbandonMessageAsync(sbMessage, cancellationToken: ct);
                            }
                            Settled(sbMessage);
                        },
                        DeadLetterAsync = async (reason, ct) =>
                        {
                            await lockRenewal.StopAsync();
                            if (!receiver.IsClosed)
                            {
                                await receiver.DeadLetterMessageAsync(sbMessage, deadLetterReason: reason, cancellationToken: ct);
                            }
                            Settled(sbMessage);
                        },
                    };
                }
            }
        }
        finally
        {
            if (Interlocked.Exchange(ref unsettled, null) is { } inHand && !_connection.IsClosing)
            {
                // Stop renewing first, so a renewal never overlaps the abandon.
                if (renewing is not null)
                {
                    await renewing.StopAsync();
                }

                // Bounded so a broker that has gone away can't hold up the host's shutdown.
                using var abandonTimeout = new CancellationTokenSource(AbandonOnCloseTimeout);
                try
                {
                    await receiver.AbandonMessageAsync(inHand, cancellationToken: abandonTimeout.Token);
                }
                catch (Exception ex) when (ex is ServiceBusException or ObjectDisposedException or OperationCanceledException)
                {
                    // The lock is lost or the link is gone: the broker redelivers once the lock expires.
                }
            }
        }
    }
}
