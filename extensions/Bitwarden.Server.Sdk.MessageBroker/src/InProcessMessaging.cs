using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.MessageBroker;

/// <summary>
/// The topics and command queues of every service in one process, for services that run in one process and send to
/// each other without a broker. A host creates one and gives it to each service with
/// <see cref="InProcessMessagingServiceCollectionExtensions.AddInProcessMessaging"/>.
/// </summary>
/// <remarks>
/// <para>
/// A message is handed to each receiving service's consumer, and a send returns only once every one has settled it.
/// Sent through an outbox, the message therefore stays in the sender's outbox until it has been handled everywhere: a
/// process that stops or fails part way sends it again when it starts, as a broker would redeliver it. A consumer that
/// asks to try again leaves it in the outbox, which tries it later with its own backoff; one that dead-letters it has the
/// outbox set it aside for investigation. Delivery is at least once.
/// </para>
/// <para>
/// A queue holds what was sent to it only while the process runs. Only an outbox's send survives the process.
/// </para>
/// </remarks>
public sealed class InProcessMessaging
{
    private readonly ConcurrentDictionary<string, InProcessQueue> _queues = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, Bound>> _subscriptions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, InProcessQueue> _commandQueues = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string MessageId, string Queue), Delivery> _deliveries = new();
    private TimeSpan _sendTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a send waits for every receiving consumer to settle the message before giving up, so an outbox defers
    /// it and sends the messages behind it. Default five seconds.
    /// </summary>
    /// <remarks>
    /// Keep it under a quarter of the outbox's lease (<c>MessageOutboxOptions.Lease</c>, thirty seconds by default):
    /// the outbox stops sending a claimed batch that close to the lease's end, so another instance never claims a
    /// message this one is still sending. A consumer that settles after the timeout isn't handed the message again;
    /// the outbox's next send waits for it.
    /// </remarks>
    public TimeSpan SendTimeout
    {
        get => _sendTimeout;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _sendTimeout = value;
        }
    }

    /// <summary>
    /// The queue of subscription <paramref name="subscription"/> to <paramref name="topic"/>, made on first use, bound to
    /// <paramref name="family"/>: as a broker binds a subscription to the families it declared, the queue receives only
    /// the topic's events of the families bound to it.
    /// </summary>
    internal InProcessQueue Subscription(string topic, string subscription, string family)
    {
        var bound = _subscriptions.GetOrAdd(topic, _ => new(StringComparer.Ordinal))
            .GetOrAdd(subscription, name => new Bound(Queue($"{topic}/{name}")));
        bound.Families.TryAdd(family, 0);
        return bound.Queue;
    }

    /// <summary>
    /// The command queue <paramref name="name"/>, made on first use.
    /// </summary>
    internal InProcessQueue CommandQueue(string name) => _commandQueues.GetOrAdd(name, Queue);

    /// <summary>
    /// Every subscription to <paramref name="topic"/>, declared by a service in the process, bound to
    /// <paramref name="family"/>.
    /// </summary>
    internal IReadOnlyCollection<InProcessQueue> SubscriptionsTo(string topic, string family) =>
        _subscriptions.TryGetValue(topic, out var subscriptions)
            ? [.. subscriptions.Values.Where(bound => bound.Families.ContainsKey(family)).Select(bound => bound.Queue)]
            : [];

    /// <summary>
    /// The command queue <paramref name="name"/>, or null when no service in the process consumes it.
    /// </summary>
    internal InProcessQueue? FindCommandQueue(string name) => _commandQueues.GetValueOrDefault(name);

    /// <summary>
    /// What became of <paramref name="messageId"/> on <paramref name="queue"/> so far: how often it was delivered there,
    /// and whether that queue has finished with it.
    /// </summary>
    internal Delivery DeliveryOf(string messageId, InProcessQueue queue) =>
        _deliveries.GetOrAdd((messageId, queue.Name), _ => new Delivery());

    /// <summary>
    /// Forgets <paramref name="messageId"/> once its send has finished on every queue.
    /// </summary>
    internal void Forget(string messageId, IEnumerable<InProcessQueue> queues)
    {
        foreach (var queue in queues)
        {
            _deliveries.TryRemove((messageId, queue.Name), out _);
        }
    }

    private InProcessQueue Queue(string name) => _queues.GetOrAdd(name, n => new InProcessQueue(n));

    /// <summary>
    /// A subscription's queue and the families bound to it.
    /// </summary>
    private sealed record Bound(InProcessQueue Queue)
    {
        public ConcurrentDictionary<string, byte> Families { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// One message's progress on one queue.
    /// </summary>
    internal sealed class Delivery
    {
        private int _count;

        /// <summary>
        /// How many times it has been handed to the queue.
        /// </summary>
        public int Count => Volatile.Read(ref _count);

        /// <summary>
        /// How the queue settled it, once it completed or dead-lettered it; null until then.
        /// </summary>
        public InProcessOutcome? Final { get; private set; }

        /// <summary>
        /// The latest hand-over's settlement, until <see cref="Conclude"/> has taken its outcome.
        /// </summary>
        public Task<InProcessOutcome>? Pending { get; set; }

        /// <summary>
        /// Counts one more delivery and returns its number, one for the first.
        /// </summary>
        public int Next() => Interlocked.Increment(ref _count);

        /// <summary>
        /// Takes the outcome of a settled hand-over: a completion or a dead-letter is final, and a request to try again
        /// leaves the next send to hand the message over again. A hand-over not yet settled stays pending.
        /// </summary>
        public void Conclude()
        {
            if (Pending is not { IsCompleted: true } settled)
            {
                return;
            }

            Pending = null;
            if (settled.Result is not InProcessOutcome.Requeued)
            {
                Final = settled.Result;
            }
        }
    }
}
