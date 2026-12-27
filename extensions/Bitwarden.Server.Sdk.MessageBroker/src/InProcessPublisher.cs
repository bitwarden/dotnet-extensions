using System.Buffers;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Sends events of family <typeparamref name="TPayload"/> to every subscription to a topic bound to that family, or
/// commands to a command queue, through <see cref="InProcessMessaging"/>, and returns once each receiving consumer has
/// settled the message.
/// </summary>
/// <remarks>
/// A queue that has already completed or dead-lettered the message isn't handed it again when the send is retried, as
/// long as the process runs. A send that a consumer asks to try again throws <see cref="InProcessDeliveryException"/>,
/// which leaves an outbox's message to be tried later; one a consumer dead-lettered throws
/// <see cref="InProcessDeadLetterException"/>, which sets it aside.
/// </remarks>
internal sealed class InProcessPublisher<TPayload, TCeiling> : Publisher<TPayload, TCeiling>
    where TPayload : PayloadCeiling<TPayload, TCeiling>, IPayloadVariants<TPayload>, IPayloadWireName<TPayload>
    where TCeiling : Payload<TPayload>.ICeiling
{
    private readonly InProcessMessaging _messaging;
    private readonly string _destination;
    private readonly bool _command;
    private readonly IMessageSerializer _serializer;
    private readonly MessageBrokerMetrics _metrics;

    public InProcessPublisher(
        InProcessMessaging messaging, string destination, bool command, IMessageSerializer serializer, MessageBrokerMetrics metrics)
    {
        _messaging = messaging;
        _destination = destination;
        _command = command;
        _serializer = serializer;
        _metrics = metrics;
    }

    protected internal override async Task SendAsync(
        IReadOnlyList<Payload<TPayload>.IVariant> variants,
        string messageId,
        CancellationToken cancellationToken)
    {
        var buffer = new ArrayBufferWriter<byte>();
        _serializer.SerializeVariants<TPayload>(variants, buffer);
        await SendRawAsync(buffer.WrittenMemory, messageId, cancellationToken);
    }

    internal override async Task SendRawAsync(ReadOnlyMemory<byte> body, string messageId, CancellationToken cancellationToken)
    {
        using var activity = MessageBrokerActivitySource.StartProducerActivity(_destination, TPayload.WireName);
        _metrics.RecordPublish(_destination, TPayload.WireName);

        IReadOnlyCollection<InProcessQueue> queues;
        if (_command)
        {
            // As a broker refuses a command to a queue that doesn't exist: nobody would ever receive it.
            queues = [_messaging.FindCommandQueue(_destination) ?? throw new BrokerUnavailableException(_destination,
                new InvalidOperationException($"No service in this process consumes the command queue '{_destination}'."))];
        }
        else
        {
            queues = _messaging.SubscriptionsTo(_destination, TPayload.WireName);
        }

        var stored = body.ToArray();
        var sent = new List<(InProcessQueue Queue, InProcessMessaging.Delivery Delivery)>();
        foreach (var queue in queues)
        {
            var delivery = _messaging.DeliveryOf(messageId, queue);
            delivery.Conclude();
            if (delivery.Final is not null)
            {
                continue;
            }

            // A consumer still holding the message from an earlier send that timed out isn't handed it again; this
            // send waits for that one.
            if (delivery.Pending is null)
            {
                var settled = new TaskCompletionSource<InProcessOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
                await queue.WriteAsync(new ReceivedMessage
                {
                    Body = stored,
                    FamilyWireName = TPayload.WireName,
                    MessageId = messageId,
                    TraceParent = activity?.Id,
                    DeliveryCount = delivery.Next(),
                    RedeliveredBySender = true,
                    CompleteAsync = _ => Settle(settled, InProcessOutcome.Completed),
                    RequeueAsync = _ => Settle(settled, InProcessOutcome.Requeued),
                    DeadLetterAsync = (_, _) => Settle(settled, InProcessOutcome.DeadLettered),
                }, cancellationToken);
                delivery.Pending = settled.Task;
            }

            sent.Add((queue, delivery));
        }

        // Bounded, so a receiver that never settles (its service stopped, or its consumer stuck) leaves this message
        // for the outbox to try later instead of holding every message behind it.
        try
        {
            await Task.WhenAll(sent.Select(s => s.Delivery.Pending!)).WaitAsync(_messaging.SendTimeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            foreach (var (_, delivery) in sent)
            {
                delivery.Conclude();
            }

            throw InProcessDeliveryException.NotSettled(
                messageId,
                [.. sent.Where(s => s.Delivery.Pending is { IsCompleted: false }).Select(s => s.Queue.Name)],
                _messaging.SendTimeout);
        }

        var requeued = new List<string>();
        foreach (var (queue, delivery) in sent)
        {
            delivery.Conclude();
            if (delivery.Final is null)
            {
                requeued.Add(queue.Name);
            }
        }

        if (requeued.Count > 0)
        {
            throw InProcessDeliveryException.Requeued(messageId, requeued);
        }

        var deadLettered = queues
            .Where(queue => _messaging.DeliveryOf(messageId, queue).Final is InProcessOutcome.DeadLettered)
            .Select(queue => queue.Name)
            .ToList();
        _messaging.Forget(messageId, queues);
        if (deadLettered.Count > 0)
        {
            throw new InProcessDeadLetterException(messageId, deadLettered);
        }
    }

    private static Task Settle(TaskCompletionSource<InProcessOutcome> settled, InProcessOutcome outcome)
    {
        settled.TrySetResult(outcome);
        return Task.CompletedTask;
    }
}
