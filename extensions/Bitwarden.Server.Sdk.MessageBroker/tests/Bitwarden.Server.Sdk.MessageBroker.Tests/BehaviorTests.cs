using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public sealed record MyItem(int Id) : MyItemPayload.ISole;

public class MyItemPayload : Payload<MyItemPayload, MyItem, MyItem>, IPayloadVariants<MyItemPayload>, IPayloadWireName<MyItemPayload>
{
    public static string WireName => "my-item";
    public static IReadOnlyList<(Type, string)> Variants => [(typeof(MyItem), nameof(MyItem))];
}

// A user service publishes multiple event types to its own outbound topic. UserCreated and
// UserDeleted are two independent payload families carried on the same topic, each tagged with
// its family wire name so downstream services bind to the one they care about.

public sealed record UserCreated(Guid UserId, string Email) : UserCreatedPayload.ISole;

public class UserCreatedPayload
    : Payload<UserCreatedPayload, UserCreated, UserCreated>,
      IPayloadVariants<UserCreatedPayload>,
      IPayloadWireName<UserCreatedPayload>
{
    public static string WireName => "user.created";
    public static IReadOnlyList<(Type, string)> Variants => [(typeof(UserCreated), "v1")];
}

public sealed record UserDeleted(Guid UserId, string Reason) : UserDeletedPayload.ISole;

public class UserDeletedPayload
    : Payload<UserDeletedPayload, UserDeleted, UserDeleted>,
      IPayloadVariants<UserDeletedPayload>,
      IPayloadWireName<UserDeletedPayload>
{
    public static string WireName => "user.deleted";
    public static IReadOnlyList<(Type, string)> Variants => [(typeof(UserDeleted), "v1")];
}

public class MessagingOptionsValidationTests
{
    [Fact]
    public void FailsWhenBothBackendsAreConfigured()
    {
        var services = new ServiceCollection();
        services.AddPublisher<MyItemPayload, MyItem>("test");
        var provider = services.BuildServiceProvider();

        var validators = provider.GetServices<IValidateOptions<MessagingOptions>>();
        var options = new MessagingOptions
        {
            AzureServiceBusConnectionString = "Endpoint=sb://fake.servicebus.windows.net/;SharedAccessKeyName=k;SharedAccessKey=abc=",
            RabbitUri = "amqp://guest:guest@localhost/",
        };

        var failed = validators
            .Select(v => v.Validate(null, options))
            .Any(r => r.Failed);

        Assert.True(failed);
    }

    [Fact]
    public void PassesWhenOnlyOneBackendIsConfigured()
    {
        var services = new ServiceCollection();
        services.AddPublisher<MyItemPayload, MyItem>("test");
        var provider = services.BuildServiceProvider();

        var validators = provider.GetServices<IValidateOptions<MessagingOptions>>();
        var options = new MessagingOptions { RabbitUri = "amqp://guest:guest@localhost/" };

        var anyFailed = validators
            .Select(v => v.Validate(null, options))
            .Any(r => r.Failed);

        Assert.False(anyFailed);
    }
}

public abstract class BehaviorTests : IAsyncLifetime
{
    private readonly List<IHost> _instances = [];

    // Brokers that keep messages between tests (the Service Bus emulator) can hand a test a
    // message an earlier test left locked: it reappears once the lock expires. Tests that count
    // what they receive number their messages from a base of their own and skip the rest.
    private readonly int _ownItemBase = Random.Shared.Next(1, 1_000_000) * 1_000;

    private MyItem OwnItem(int index) => new(_ownItemBase + index);

    private bool IsOwnItem(MyItem item, out int index)
    {
        index = item.Id - _ownItemBase;
        return index is >= 0 and < 1_000;
    }

    protected abstract Dictionary<string, string?> CreateConfig();

    /// <summary>Topic/queue name used for all registrations.</summary>
    protected virtual string TopicName => "test";

    /// <summary>Default subscription name. Defaults to <see cref="TopicName"/>.</summary>
    protected virtual string SubscriptionName => TopicName;

    /// <summary>The keyed service key for the default subscriber.</summary>
    protected string SubscriptionKey => $"{TopicName}/{SubscriptionName}";

    /// <summary>The keyed service key for the <see cref="Publisher{TPayload, TCeiling}"/> on <see cref="TopicName"/>.</summary>
    protected string PublisherKey => MessageBrokerKeys.Publisher<MyItemPayload>(TopicName);

    /// <summary>
    /// Whether the broker automatically redelivers a message whose lock has expired without the
    /// consumer settling it. False for the in-memory channel backend (no lock concept).
    /// </summary>
    protected virtual bool SupportsAutomaticRedelivery => true;

    /// <summary>
    /// Whether disposing the <see cref="IAsyncEnumerator{T}"/> returned by
    /// <see cref="ISubscriber{T}.SubscribeAsync"/> immediately requeues any unsettled message
    /// held by that enumerator. True for broker backends (the ASB receiver abandons the message it
    /// holds before closing; Rabbit requeues unacked messages on channel close). False for the in-memory channel
    /// backend, which simply discards the message.
    /// </summary>
    protected virtual bool SupportsDisposalRequeue => true;

    /// <summary>
    /// How long to wait after not settling a message before expecting the broker to redeliver it.
    /// Override when the broker is configured with a shorter lock/consumer timeout.
    /// </summary>
    protected virtual TimeSpan LockExpiryDelay => TimeSpan.FromSeconds(35);

    /// <summary>
    /// Creates the primary host with publisher, default subscriber, and the two pub-sub
    /// subscriber groups ("pm" and "sm") pre-registered so all tests share one host.
    /// </summary>
    protected virtual Task<IHost> CreateInstanceAsync() => BuildHostAsync(services =>
    {
        services.AddPublisher<MyItemPayload, MyItem>(TopicName);
        services.AddSubscriber<MyItemPayload, MyItem>(TopicName, SubscriptionName);
        services.AddSubscriber<MyItemPayload, MyItem>(TopicName, "pm");
        services.AddSubscriber<MyItemPayload, MyItem>(TopicName, "sm");
    });

    /// <summary>
    /// Returns the host to use as a secondary participant (competing consumer or additional
    /// subscriber group). The default creates a new independent host; override to return
    /// <paramref name="originalHost"/> when the backend shares state within a single process
    /// (in-memory channels, ASB emulator with one connection pool, etc.).
    /// </summary>
    protected virtual Task<IHost> CreateSecondaryInstanceAsync(IHost originalHost, string? subscriptionName = null) =>
        BuildHostAsync(services =>
        {
            services.AddPublisher<MyItemPayload, MyItem>(TopicName);
            services.AddSubscriber<MyItemPayload, MyItem>(TopicName, subscriptionName ?? SubscriptionName);
        });

    /// <summary>
    /// Topic/queue name used for the multi-family scenarios. Separated from <see cref="TopicName"/>
    /// so a backend with pre-declared topology (Azure Service Bus emulator JSON) can point this at
    /// the pre-declared multi-family topic while <see cref="TopicName"/> stays on the single-family
    /// one.
    /// </summary>
    protected virtual string MultiFamilyTopicName => $"{TopicName}-events";

    /// <summary>Subscription name for the <see cref="UserCreatedPayload"/> subscriber in multi-family tests.</summary>
    protected const string VaultSubscription = "vault";

    /// <summary>Subscription name for the <see cref="UserDeletedPayload"/> subscriber in multi-family tests.</summary>
    protected const string OrganizationsSubscription = "organizations";

    /// <summary>
    /// Builds a host registering two publishers + two subscribers on a single topic, one family
    /// each. Backends that need extra topology work (Rabbit routing-key bindings, ASB Correlation
    /// filters) pick it up via <see cref="PreStartAsync"/> or the fixture's pre-declared config.
    /// </summary>
    protected virtual Task<IHost> CreateMultiFamilyInstanceAsync() => BuildHostAsync(services =>
    {
        services.AddPublisher<UserCreatedPayload, UserCreated>(MultiFamilyTopicName);
        services.AddPublisher<UserDeletedPayload, UserDeleted>(MultiFamilyTopicName);
        services.AddSubscriber<UserCreatedPayload, UserCreated>(MultiFamilyTopicName, VaultSubscription);
        services.AddSubscriber<UserDeletedPayload, UserDeleted>(MultiFamilyTopicName, OrganizationsSubscription);
    });

    protected async Task<IHost> BuildHostAsync(Action<IServiceCollection> configure) => await BuildHostAsync(CreateConfig(), configure);

    protected async Task<IHost> BuildHostAsync(Dictionary<string, string?> config, Action<IServiceCollection> configure)
    {
        var host = new HostBuilder()
            .ConfigureAppConfiguration(b => b.AddInMemoryCollection(config))
            .ConfigureServices(services =>
            {
                services.AddMetrics();
                configure(services);
                services.AddOptions<MessagingOptions>().BindConfiguration("");
            })
            .Build();
        await PreStartAsync(host, TestContext.Current.CancellationToken);
        await host.StartAsync(TestContext.Current.CancellationToken);
        _instances.Add(host);
        return host;
    }

    /// <summary>
    /// A subscription that dead-letters a message after a fixed number of deliveries, and how to
    /// confirm a message reached its dead-letter destination.
    /// </summary>
    /// <param name="Publisher">Publishes to the subscription's topic.</param>
    /// <param name="Subscriber">Receives from the subscription.</param>
    /// <param name="Deliveries">How many times a message returned on every delivery is delivered before it is dead-lettered.</param>
    /// <param name="AssertDeadLetteredAsync">Fails unless the message with this identifier was dead-lettered.</param>
    protected sealed record DeliveryLimitedSubscription(
        Publisher<MyItemPayload, MyItem> Publisher,
        ISubscriber<MyItemPayload, MyItem> Subscriber,
        int Deliveries,
        Func<string, Task> AssertDeadLetteredAsync);

    /// <summary>Creates a subscription whose messages are dead-lettered after a fixed number of deliveries.</summary>
    protected abstract Task<DeliveryLimitedSubscription> CreateDeliveryLimitedSubscriptionAsync();

    /// <summary>
    /// Runs after the host is built but before <see cref="IHost.StartAsync"/>. Backends can override
    /// to declare broker topology (exchanges, queues, subscriptions) before publishers and
    /// subscribers connect. The default is a no-op.
    /// </summary>
    protected virtual Task PreStartAsync(IHost host, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    /// <summary>
    /// Runs before each test. Override to drain stale messages from persistent broker
    /// subscriptions so tests start with an empty queue.
    /// </summary>
    public virtual ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public virtual async ValueTask DisposeAsync()
    {
        foreach (var host in _instances)
        {
            await host.StopAsync();
            host.Dispose();
        }
    }

    /// <summary>
    /// A message returned on every delivery is delivered up to its subscription's delivery limit, with
    /// the count rising each time, and is then dead-lettered rather than redelivered forever.
    /// </summary>
    [Fact(Timeout = 90 * 1000)]
    public async Task MessageReturnedOnEveryDeliveryIsDeadLetteredAtTheDeliveryLimit()
    {
        var limited = await CreateDeliveryLimitedSubscriptionAsync();
        // A subscription can be shared with other tests; this test's message is told apart by its id.
        var id = Random.Shared.Next(1_000_000, int.MaxValue);
        await limited.Publisher.Publish(new MyItem(id)).SendAsync(TestContext.Current.CancellationToken);

        var deliveries = new List<int>();
        string? messageId = null;
        using var receiveCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        receiveCts.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            await foreach (var envelope in limited.Subscriber.SubscribeAsync(receiveCts.Token))
            {
                if (envelope.Payload.Id != id)
                {
                    await envelope.CompleteAsync(TestContext.Current.CancellationToken);
                    continue;
                }

                messageId ??= envelope.MessageId;
                deliveries.Add(envelope.DeliveryCount);
                await envelope.RequeueAsync(cancellationToken: TestContext.Current.CancellationToken);
                Assert.True(deliveries.Count <= limited.Deliveries,
                    $"Delivered {deliveries.Count} times past a limit of {limited.Deliveries} deliveries.");

                // Once the limit is reached, wait a few seconds more for a delivery that shouldn't come.
                if (deliveries.Count == limited.Deliveries)
                {
                    receiveCts.CancelAfter(TimeSpan.FromSeconds(3));
                }
            }
        }
        catch (OperationCanceledException) { /* expected: nothing more to deliver */ }
        catch (BrokerDisconnectedException) { /* expected: channel closed on iterator dispose */ }

        Assert.Equal(Enumerable.Range(1, limited.Deliveries), deliveries);
        await limited.AssertDeadLetteredAsync(messageId!);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task SimpleAsync()
    {
        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var secondaryHost = await CreateSecondaryInstanceAsync(host);
        var subscriber = secondaryHost.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        await publisher.Publish(new MyItem(1)).SendAsync(TestContext.Current.CancellationToken);

        await foreach (var envelope in subscriber.SubscribeAsync(TestContext.Current.CancellationToken))
        {
            await envelope.CompleteAsync(TestContext.Current.CancellationToken);
            break;
        }
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task CallerSuppliedMessageIdReachesTheSubscriber()
    {
        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var subscriber = host.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);
        var messageId = Guid.CreateVersion7().ToString();

        var marker = Random.Shared.Next();
        await publisher.Publish(new MyItem(marker)).SendAsync(messageId, TestContext.Current.CancellationToken);

        await foreach (var envelope in subscriber.SubscribeAsync(TestContext.Current.CancellationToken))
        {
            await envelope.CompleteAsync(TestContext.Current.CancellationToken);
            if (envelope.Payload.Id != marker)
            {
                continue;
            }

            Assert.Equal(messageId, envelope.MessageId);
            break;
        }
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task EachSendWithoutAnIdentifierGetsANewVersion7Guid()
    {
        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var subscriber = host.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        var markers = new HashSet<int> { Random.Shared.Next(), Random.Shared.Next() };
        foreach (var marker in markers)
        {
            await publisher.Publish(new MyItem(marker)).SendAsync(TestContext.Current.CancellationToken);
        }

        var ids = new List<string>();
        await foreach (var envelope in subscriber.SubscribeAsync(TestContext.Current.CancellationToken))
        {
            await envelope.CompleteAsync(TestContext.Current.CancellationToken);
            if (!markers.Contains(envelope.Payload.Id))
            {
                continue;
            }

            ids.Add(envelope.MessageId);
            if (ids.Count == markers.Count)
            {
                break;
            }
        }

        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(ids, id => Assert.Equal(7, Guid.Parse(id).Version));
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task ARawSendDeliversTheBodyUnderItsIdentifier()
    {
        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var subscriber = host.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);
        var serializer = host.Services.GetRequiredKeyedService<IMessageSerializer>(PublisherKey);
        var marker = Random.Shared.Next();
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        serializer.SerializeVariants<MyItemPayload>([new MyItem(marker)], buffer);
        var messageId = Guid.CreateVersion7().ToString();

        await publisher.SendRawAsync(buffer.WrittenMemory, messageId, TestContext.Current.CancellationToken);

        await foreach (var envelope in subscriber.SubscribeAsync(TestContext.Current.CancellationToken))
        {
            await envelope.CompleteAsync(TestContext.Current.CancellationToken);
            if (envelope.Payload.Id != marker)
            {
                continue;
            }

            Assert.Equal(messageId, envelope.MessageId);
            break;
        }
    }

    [Theory(Timeout = 60 * 1000)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("注文-123")]
    public async Task BlankOrNonAsciiMessageIdIsRefused(string messageId)
    {
        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);

        await Assert.ThrowsAsync<ArgumentException>(
            () => publisher.Publish(new MyItem(1)).SendAsync(messageId, TestContext.Current.CancellationToken));
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task OverlongMessageIdIsRefused()
    {
        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var messageId = new string('a', PublisherExtensions.MaxMessageIdLength + 1);

        await Assert.ThrowsAsync<ArgumentException>(
            () => publisher.Publish(new MyItem(1)).SendAsync(messageId, TestContext.Current.CancellationToken));
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task EarlyMessagesCanBeProcessed()
    {
        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);

        await publisher.Publish(OwnItem(1)).SendAsync(TestContext.Current.CancellationToken);
        await publisher.Publish(OwnItem(2)).SendAsync(TestContext.Current.CancellationToken);

        var count = 0;
        var secondaryHost = await CreateSecondaryInstanceAsync(host);
        var subscriber = secondaryHost.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);
        await foreach (var envelope in subscriber.SubscribeAsync(TestContext.Current.CancellationToken))
        {
            await envelope.CompleteAsync(TestContext.Current.CancellationToken);
            if (!IsOwnItem(envelope.Payload, out _))
            {
                continue;
            }

            if (++count >= 2)
            {
                break;
            }
        }

        Assert.Equal(2, count);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task AbandonedMessageIsRedelivered()
    {
        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var subscriber = (await CreateSecondaryInstanceAsync(host)).Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        await publisher.Publish(OwnItem(1)).SendAsync(TestContext.Current.CancellationToken);

        // Explicitly return the message (abandon it for redelivery) twice, then complete it. Each return
        // must be counted, not just flagged as delivered before. One subscription throughout: closing one
        // returns whatever it holds, which a broker may count as a failed delivery of its own.
        var deliveries = new List<int>();
        await foreach (var envelope in subscriber.SubscribeAsync(TestContext.Current.CancellationToken))
        {
            if (!IsOwnItem(envelope.Payload, out var index))
            {
                await envelope.CompleteAsync(TestContext.Current.CancellationToken);
                continue;
            }

            Assert.Equal(1, index);
            deliveries.Add(envelope.DeliveryCount);
            if (deliveries.Count < 3)
            {
                await envelope.RequeueAsync(cancellationToken: TestContext.Current.CancellationToken);
                continue;
            }

            await envelope.CompleteAsync(TestContext.Current.CancellationToken);
            break;
        }

        Assert.Equal([1, 2, 3], deliveries);
    }

    /// <summary>
    /// Verifies that disposing the <see cref="IAsyncEnumerator{T}"/> without settling the
    /// current envelope immediately makes the message available again — the broker interprets
    /// enumerator disposal (receiver/channel close) as abandonment and requeues at once,
    /// without waiting for any lock timeout.
    /// </summary>
    [Fact(Timeout = 60 * 1000)]
    public async Task DisposingEnumeratorWithUnsettledMessageRequeuesImmediately()
    {
        Assert.SkipUnless(SupportsDisposalRequeue,
            "This backend does not requeue unsettled messages on enumerator disposal (in-memory channel discards them).");

        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var subscriber = (await CreateSecondaryInstanceAsync(host)).Services
            .GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        await publisher.Publish(new MyItem(1)).SendAsync(TestContext.Current.CancellationToken);

        // Receive without settling, then dispose the enumerator — this closes the underlying
        // receiver/channel, which the broker treats as abandonment.
        var ct = TestContext.Current.CancellationToken;
        var enumerator = subscriber.SubscribeAsync(ct).GetAsyncEnumerator(ct);
        await enumerator.MoveNextAsync();
        Assert.Equal(1, enumerator.Current.Payload.Id);
        Assert.Equal(1, enumerator.Current.DeliveryCount);
        await enumerator.DisposeAsync(); // unsettled — broker must requeue immediately

        // The message must be immediately available with an incremented DeliveryCount. The deadline is
        // shorter than any broker lock, so a message that only comes back once its lock expires fails.
        using var redeliveryDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        redeliveryDeadline.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            await foreach (var envelope in subscriber.SubscribeAsync(redeliveryDeadline.Token))
            {
                Assert.Equal(1, envelope.Payload.Id);
                Assert.True(envelope.DeliveryCount > 1,
                    $"Expected DeliveryCount > 1 after enumerator disposal but got {envelope.DeliveryCount}.");
                await envelope.CompleteAsync(ct);
                break;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Assert.Fail("The unsettled message was not requeued within 10 seconds of disposing the enumerator.");
        }
    }

    /// <summary>
    /// Verifies that a message whose lock expires without the consumer settling it is
    /// automatically redelivered by the broker with an incremented <see cref="Envelope{T}.DeliveryCount"/>.
    /// This test is <c>Explicit</c> because it requires a real broker configured with a short
    /// lock timeout, and it must wait for that timeout to elapse before asserting redelivery.
    /// Run with <c>--explicit on</c> or <c>--explicit only</c>.
    /// </summary>
    [Fact(Explicit = true, Timeout = 5 * 60 * 1000)]
    public async Task UnsettledEnvelopeIsRedeliveredAfterLockExpiry()
    {
        Assert.SkipUnless(SupportsAutomaticRedelivery,
            "This backend does not support automatic lock-expiry redelivery (in-memory channel has no lock concept).");

        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var subscriber = (await CreateSecondaryInstanceAsync(host)).Services
            .GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        await publisher.Publish(new MyItem(99)).SendAsync(TestContext.Current.CancellationToken);

        // Hold the enumerator open so the broker keeps the lock alive — disposing it would
        // abandon the message immediately rather than letting the lock time out naturally.
        var ct = TestContext.Current.CancellationToken;
        var enumerator = subscriber.SubscribeAsync(ct).GetAsyncEnumerator(ct);
        try
        {
            await enumerator.MoveNextAsync();
            var first = enumerator.Current;
            Assert.Equal(99, first.Payload.Id);
            Assert.Equal(1, first.DeliveryCount);
            // Intentionally unsettled — the enumerator stays open so the broker holds the lock.

            // Wait for the broker to reclaim the expired lock and redeliver.
            await Task.Delay(LockExpiryDelay, ct);

            // The redelivered message must arrive on the same open receiver with DeliveryCount > 1.
            await enumerator.MoveNextAsync();
            var redelivered = enumerator.Current;
            Assert.Equal(99, redelivered.Payload.Id);
            Assert.True(redelivered.DeliveryCount > 1,
                $"Expected DeliveryCount > 1 after lock expiry but got {redelivered.DeliveryCount}.");
            await redelivered.CompleteAsync(ct);
        }
        finally
        {
            await enumerator.DisposeAsync();
        }
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task StoppingSubscriberDoesNotLoseMessages()
    {
        const int total = 5;
        const int firstBatch = 2;

        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);

        for (var i = 0; i < total; i++)
        {
            await publisher.Publish(OwnItem(i)).SendAsync(TestContext.Current.CancellationToken);
        }

        // First subscriber receives and completes firstBatch messages, then stops.
        var firstHost = await CreateSecondaryInstanceAsync(host);
        var firstIds = new List<int>();
        await foreach (var envelope in firstHost.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey)
            .SubscribeAsync(TestContext.Current.CancellationToken))
        {
            await envelope.CompleteAsync(TestContext.Current.CancellationToken);
            if (!IsOwnItem(envelope.Payload, out var index))
            {
                continue;
            }

            firstIds.Add(index);
            if (firstIds.Count >= firstBatch)
            {
                break;
            }
        }

        // Dispose the first subscriber's host (simulates host shutdown).
        if (!ReferenceEquals(firstHost, host))
        {
            await firstHost.StopAsync(TestContext.Current.CancellationToken);
            firstHost.Dispose();
        }

        // Remaining messages must be visible to a new subscriber.
        var secondHost = await CreateSecondaryInstanceAsync(host);
        var secondIds = new List<int>();
        await foreach (var envelope in secondHost.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey)
            .SubscribeAsync(TestContext.Current.CancellationToken))
        {
            await envelope.CompleteAsync(TestContext.Current.CancellationToken);
            if (!IsOwnItem(envelope.Payload, out var index))
            {
                continue;
            }

            secondIds.Add(index);
            if (secondIds.Count >= total - firstBatch)
            {
                break;
            }
        }

        var allIds = firstIds.Concat(secondIds).Order().ToList();
        Assert.Equal(Enumerable.Range(0, total).ToList(), allIds);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task SubscriberCompletesWhenHostDisposed()
    {
        var host = await CreateInstanceAsync();
        var subscriber = host.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        // Subscribe without any external cancellation — the stream must terminate on its own
        // when the host is disposed.
        var subscribeTask = Task.Run(async () =>
        {
            await foreach (var _ in subscriber.SubscribeAsync(CancellationToken.None)) { }
        }, TestContext.Current.CancellationToken);

        // Give the consumer time to register with the broker.
        await Task.Delay(200, TestContext.Current.CancellationToken);

        await host.StopAsync(TestContext.Current.CancellationToken);
        host.Dispose();

        // If the backend doesn't signal termination on disposal this will hang until the test timeout.
        await subscribeTask.WaitAsync(TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task SubscriberCompletesWhenHostDisposedWhileConnecting()
    {
        // Dispose the host while the subscriber may still be opening its connection to the
        // broker. However early the host goes away, the stream must end without an exception.
        foreach (var delay in new[] { 0, 1, 5, 10, 20 })
        {
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var host = await CreateInstanceAsync();
                var subscriber = host.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

                var subscribeTask = Task.Run(async () =>
                {
                    await foreach (var _ in subscriber.SubscribeAsync(CancellationToken.None)) { }
                }, TestContext.Current.CancellationToken);

                await Task.Delay(delay, TestContext.Current.CancellationToken);
                await host.StopAsync(TestContext.Current.CancellationToken);
                host.Dispose();

                await subscribeTask.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            }
        }
    }

    /// <summary>
    /// Returns config that points to a broker that is unreachable from the start, or null if
    /// this backend cannot be configured to fail on publish (e.g., in-memory channel which
    /// never fails to accept messages). When non-null, the publish exception test is executed.
    /// </summary>
    protected virtual Dictionary<string, string?>? CreateBrokerDownConfig() => null;

    /// <summary>
    /// Starts a temporary broker instance that can be stopped mid-test to simulate a
    /// mid-stream disconnect. Returns the config and a delegate to stop the broker, or null
    /// to skip the subscribe-disconnect exception test for this backend.
    /// </summary>
    protected virtual Task<(Dictionary<string, string?> config, Func<Task> stopBrokerAsync)?>
        TrySetupDroppableBrokerAsync() =>
        Task.FromResult<(Dictionary<string, string?>, Func<Task>)?>(null);

    [Fact(Timeout = 60 * 1000)]
    public async Task PublishThrowsBrokerUnavailableExceptionWhenBrokerIsDown()
    {
        var config = CreateBrokerDownConfig();
        Assert.SkipWhen(config is null, "This backend cannot be configured to fail on publish (e.g., in-memory channel).");

        var host = await BuildHostAsync(config, services => services.AddPublisher<MyItemPayload, MyItem>(TopicName));
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);

        var ex = await Assert.ThrowsAsync<BrokerUnavailableException>(
            () => publisher.Publish(new MyItem(1)).SendAsync(TestContext.Current.CancellationToken));

        Assert.Equal(TopicName, ex.TopicName);
        Assert.NotNull(ex.InnerException);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task SubscribeThrowsBrokerDisconnectedExceptionWhenBrokerGoesDown()
    {
        var result = await TrySetupDroppableBrokerAsync();
        Assert.SkipWhen(result is null, "This backend does not support mid-stream broker disconnection testing.");

        var (config, stopBrokerAsync) = result.Value;
        var host = await BuildHostAsync(config, services =>
        {
            services.AddPublisher<MyItemPayload, MyItem>(TopicName);
            services.AddSubscriber<MyItemPayload, MyItem>(TopicName, SubscriptionName);
        });
        var subscriber = host.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        var subscribeTask = Task.Run(async () =>
        {
            await foreach (var _ in subscriber.SubscribeAsync(TestContext.Current.CancellationToken)) { }
        }, TestContext.Current.CancellationToken);

        // Give the subscriber time to connect and register with the broker.
        await Task.Delay(500, TestContext.Current.CancellationToken);
        await stopBrokerAsync();

        var ex = await Assert.ThrowsAsync<BrokerDisconnectedException>(() => subscribeTask);
        Assert.Equal(TopicName, ex.TopicName);
        Assert.NotNull(ex.InnerException);
    }

    /// <summary>
    /// Injects a message with a null JSON body directly into the broker to trigger the
    /// dead-letter / discard path. Returns false if the backend does not support raw
    /// injection (e.g., in-memory channels); the test is then skipped.
    /// </summary>
    protected virtual Task<bool> TryInjectInvalidMessageAsync(string topicName) =>
        Task.FromResult(false);

    /// <summary>
    /// Injects a message with a malformed JSON body directly into the broker to trigger the
    /// deserialize-throws / dead-letter path. Returns false if the backend does not support raw
    /// injection; the test is then skipped.
    /// </summary>
    protected virtual Task<bool> TryInjectMalformedJsonMessageAsync(string topicName) =>
        Task.FromResult(false);

    [Fact(Timeout = 60 * 1000)]
    public async Task DeadLettersUndeserializableMessage()
    {
        var host = await CreateInstanceAsync();

        var injected = await TryInjectInvalidMessageAsync(TopicName);
        Assert.SkipWhen(!injected, "This backend does not support raw message injection (in-memory channel only accepts typed messages).");

        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var secondaryHost = await CreateSecondaryInstanceAsync(host);
        var subscriber = secondaryHost.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        // Publish a valid message after the undeserializable one.
        await publisher.Publish(new MyItem(99)).SendAsync(TestContext.Current.CancellationToken);

        // The subscriber must discard the null-body message (dead-letter / nack without requeue)
        // and deliver the valid message without blocking.
        await foreach (var envelope in subscriber.SubscribeAsync(TestContext.Current.CancellationToken))
        {
            Assert.Equal(99, envelope.Payload.Id);
            await envelope.CompleteAsync(TestContext.Current.CancellationToken);
            break;
        }
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task DeadLettersMalformedJsonMessage()
    {
        var host = await CreateInstanceAsync();

        var injected = await TryInjectMalformedJsonMessageAsync(TopicName);
        Assert.SkipWhen(!injected, "This backend does not support raw message injection (in-memory channel only accepts typed messages).");

        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var secondaryHost = await CreateSecondaryInstanceAsync(host);
        var subscriber = secondaryHost.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        // Publish a valid message after the malformed one.
        await publisher.Publish(new MyItem(99)).SendAsync(TestContext.Current.CancellationToken);

        // The subscriber must dead-letter the malformed message (JsonException in the catch block)
        // and deliver the valid message without blocking.
        await foreach (var envelope in subscriber.SubscribeAsync(TestContext.Current.CancellationToken))
        {
            Assert.Equal(99, envelope.Payload.Id);
            await envelope.CompleteAsync(TestContext.Current.CancellationToken);
            break;
        }
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task MetricsAreEmittedOnPublish()
    {
        var host = await CreateInstanceAsync();
        var meterFactory = host.Services.GetRequiredService<IMeterFactory>();
        using var collector = new MetricCollector<long>(
            meterFactory, "Bitwarden.Server.Sdk.MessageBroker", "messaging.client.published.messages");

        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        await publisher.Publish(new MyItem(1)).SendAsync(TestContext.Current.CancellationToken);

        var measurement = Assert.Single(collector.GetMeasurementSnapshot());
        Assert.Equal(1, measurement.Value);
        Assert.Equal(TopicName, measurement.Tags["messaging.destination.name"]);
        Assert.Equal(MyItemPayload.WireName, measurement.Tags["messaging.payload.family"]);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task MetricsAreEmittedOnConsume()
    {
        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);

        // The subscriber lives on the secondary host (possibly a separate DI container),
        // so the consume metric is emitted into that host's IMeterFactory.
        var secondaryHost = await CreateSecondaryInstanceAsync(host);
        var meterFactory = secondaryHost.Services.GetRequiredService<IMeterFactory>();
        using var collector = new MetricCollector<long>(
            meterFactory, "Bitwarden.Server.Sdk.MessageBroker", "messaging.client.consumed.messages");
        var subscriber = secondaryHost.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        await publisher.Publish(new MyItem(1)).SendAsync(TestContext.Current.CancellationToken);

        await foreach (var envelope in subscriber.SubscribeAsync(TestContext.Current.CancellationToken))
        {
            await envelope.CompleteAsync(TestContext.Current.CancellationToken);
            break;
        }

        var measurement = Assert.Single(collector.GetMeasurementSnapshot());
        Assert.Equal(1, measurement.Value);
        Assert.Equal(TopicName, measurement.Tags["messaging.destination.name"]);
        Assert.Equal(MyItemPayload.WireName, measurement.Tags["messaging.payload.family"]);
        Assert.Equal(nameof(MyItem), measurement.Tags["messaging.variant.name"]);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task TracingSpansAreCreatedOnPublish()
    {
        // ConcurrentBag: ActivityStarted fires on arbitrary threads (parallel tests share the
        // global ActivitySource), so List<Activity> is not safe here.
        var activities = new ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Bitwarden.Server.Sdk.MessageBroker",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = activities.Add,
        };
        ActivitySource.AddActivityListener(listener);

        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);

        // Snapshot before publish so activities from other parallel tests are excluded.
        var before = activities.ToHashSet(ReferenceEqualityComparer.Instance);
        await publisher.Publish(new MyItem(1)).SendAsync(TestContext.Current.CancellationToken);
        var activity = Assert.Single(activities, a => !before.Contains(a) && a.OperationName == $"{TopicName} publish");

        Assert.Equal(ActivityKind.Producer, activity.Kind);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task TracingSpansAreCreatedOnConsumeAndLinkedToProducerSpan()
    {
        var activities = new ConcurrentBag<Activity>();
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Bitwarden.Server.Sdk.MessageBroker",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activities.Add,
        };
        ActivitySource.AddActivityListener(activityListener);

        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var secondaryHost = await CreateSecondaryInstanceAsync(host);
        var subscriber = secondaryHost.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        var before = activities.ToHashSet(ReferenceEqualityComparer.Instance);
        var messageId = Guid.CreateVersion7().ToString();
        await publisher.Publish(new MyItem(1)).SendAsync(messageId, TestContext.Current.CancellationToken);

        await foreach (var envelope in subscriber.SubscribeAsync(TestContext.Current.CancellationToken))
        {
            await envelope.CompleteAsync(TestContext.Current.CancellationToken);
            if (envelope.MessageId == messageId)
            {
                break;
            }
        }

        AssertConsumerSpans(activities, before);
    }

    protected virtual void AssertConsumerSpans(ConcurrentBag<Activity> activities, HashSet<object?> before)
    {
        var publishSpan = Assert.Single(activities, a => !before.Contains(a) && a.OperationName == $"{TopicName} publish");
        // A stray message's receive span has no link to this publish; look for the one that does.
        var receiveSpan = Assert.Single(activities, a => !before.Contains(a) && a.OperationName == $"{TopicName} receive"
            && a.ParentSpanId == publishSpan.SpanId);
        Assert.Equal(ActivityKind.Consumer, receiveSpan.Kind);
    }

    /// <summary>
    /// Asserts that both competing consumers received at least one message, verifying fair
    /// distribution. Backends where the scheduler does not guarantee interleaving (e.g. the
    /// in-memory channel) may override this to skip the assertion.
    /// </summary>
    protected virtual void AssertFairDistribution(ConcurrentBag<int> received1, ConcurrentBag<int> received2)
    {
        Assert.NotEmpty(received1);
        Assert.NotEmpty(received2);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task CompetingConsumersBothHandleMessages()
    {
        const int messageCount = 20;

        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var subscriber1 = (await CreateSecondaryInstanceAsync(host)).Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);
        var subscriber2 = (await CreateSecondaryInstanceAsync(host)).Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        var received1 = new ConcurrentBag<int>();
        var received2 = new ConcurrentBag<int>();
        var totalReceived = 0;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        async Task CollectAsync(ISubscriber<MyItemPayload, MyItem> subscriber, ConcurrentBag<int> bag)
        {
            try
            {
                await foreach (var envelope in subscriber.SubscribeAsync(cts.Token))
                {
                    await envelope.CompleteAsync(TestContext.Current.CancellationToken);
                    if (!IsOwnItem(envelope.Payload, out var index))
                    {
                        continue;
                    }

                    bag.Add(index);
                    if (Interlocked.Increment(ref totalReceived) >= messageCount)
                    {
                        cts.Cancel();
                    }
                }
            }
            catch (OperationCanceledException) { }
        }

        var collectTask = Task.WhenAll(
            CollectAsync(subscriber1, received1),
            CollectAsync(subscriber2, received2));

        // Both subscribers must be actively waiting before messages arrive so that fair
        // competing-consumer distribution holds. Without this, the first subscriber to run
        // can drain the entire channel / exhaust the broker's prefetch window before the
        // second registers. There is no externally observable signal for "subscriber is now
        // waiting", so a small delay is the pragmatic synchronisation point here.
        await Task.Delay(200, TestContext.Current.CancellationToken);

        for (var i = 0; i < messageCount; i++)
        {
            await publisher.Publish(OwnItem(i)).SendAsync(TestContext.Current.CancellationToken);
        }

        await collectTask;

        var allIds = received1.Concat(received2).Order().ToList();
        Assert.Equal(Enumerable.Range(0, messageCount).ToList(), allIds);
        AssertFairDistribution(received1, received2);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task MultiplePublishersAndCompetingConsumersEachMessageDeliveredOnce()
    {
        const int messagesPerPublisher = 10;
        const int totalMessages = messagesPerPublisher * 2;

        var host = await CreateInstanceAsync();
        var publisher1 = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var subscriber1 = host.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        var secondaryHost = await CreateSecondaryInstanceAsync(host);
        var publisher2 = secondaryHost.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var subscriber2 = secondaryHost.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        var received1 = new ConcurrentBag<int>();
        var received2 = new ConcurrentBag<int>();
        var totalReceived = 0;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        async Task CollectAsync(ISubscriber<MyItemPayload, MyItem> subscriber, ConcurrentBag<int> bag)
        {
            try
            {
                await foreach (var envelope in subscriber.SubscribeAsync(cts.Token))
                {
                    await envelope.CompleteAsync(TestContext.Current.CancellationToken);
                    if (!IsOwnItem(envelope.Payload, out var index))
                    {
                        continue;
                    }

                    bag.Add(index);
                    if (Interlocked.Increment(ref totalReceived) >= totalMessages)
                    {
                        cts.Cancel();
                    }
                }
            }
            catch (OperationCanceledException) { }
        }

        var collectTask = Task.WhenAll(
            CollectAsync(subscriber1, received1),
            CollectAsync(subscriber2, received2));

        // Both subscribers must be actively waiting before messages arrive — see
        // CompetingConsumersBothHandleMessages for the full explanation.
        await Task.Delay(200, TestContext.Current.CancellationToken);

        await Task.WhenAll(
            Task.Run(async () =>
            {
                for (var i = 0; i < messagesPerPublisher; i++)
                {
                    await publisher1.Publish(OwnItem(i)).SendAsync(TestContext.Current.CancellationToken);
                }
            }, TestContext.Current.CancellationToken),
            Task.Run(async () =>
            {
                for (var i = messagesPerPublisher; i < totalMessages; i++)
                {
                    await publisher2.Publish(OwnItem(i)).SendAsync(TestContext.Current.CancellationToken);
                }
            }, TestContext.Current.CancellationToken));

        await collectTask;

        // Every message from both publishers must appear exactly once across both subscribers —
        // duplicates or drops would shift the sorted sequence off Enumerable.Range(0, totalMessages).
        var allIds = received1.Concat(received2).Order().ToList();
        Assert.Equal(Enumerable.Range(0, totalMessages).ToList(), allIds);
        AssertFairDistribution(received1, received2);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task MultiplePublishersDeliverToSingleSubscriber()
    {
        const int messagesPerPublisher = 10;

        var host = await CreateInstanceAsync();
        var publisher1 = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var subscriber = host.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        var secondaryHost = await CreateSecondaryInstanceAsync(host);
        var publisher2 = secondaryHost.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);

        var received = new ConcurrentBag<int>();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var subscribeTask = Task.Run(async () =>
        {
            try
            {
                await foreach (var envelope in subscriber.SubscribeAsync(cts.Token))
                {
                    await envelope.CompleteAsync(TestContext.Current.CancellationToken);
                    if (!IsOwnItem(envelope.Payload, out var index))
                    {
                        continue;
                    }

                    received.Add(index);
                    if (received.Count >= messagesPerPublisher * 2)
                    {
                        cts.Cancel();
                    }
                }
            }
            catch (OperationCanceledException) { }
        }, TestContext.Current.CancellationToken);

        // Publisher 1 sends IDs 0..9, publisher 2 sends IDs 10..19 concurrently.
        await Task.WhenAll(
            Task.Run(async () =>
            {
                for (var i = 0; i < messagesPerPublisher; i++)
                {
                    await publisher1.Publish(OwnItem(i)).SendAsync(TestContext.Current.CancellationToken);
                }
            }, TestContext.Current.CancellationToken),
            Task.Run(async () =>
            {
                for (var i = messagesPerPublisher; i < messagesPerPublisher * 2; i++)
                {
                    await publisher2.Publish(OwnItem(i)).SendAsync(TestContext.Current.CancellationToken);
                }
            }, TestContext.Current.CancellationToken));

        await subscribeTask;

        Assert.Equal(Enumerable.Range(0, messagesPerPublisher * 2).ToList(), received.Order().ToList());
    }

    // --- Pub-sub tests ---
    // A work-queue is just pub-sub with one subscriber group. These tests exercise
    // multiple independent groups receiving the same messages, which is the general case.

    [Fact(Timeout = 60 * 1000)]
    public async Task EachSubscriberGroupReceivesEveryMessage()
    {
        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var pmHost = await CreateSecondaryInstanceAsync(host, "pm");
        var smHost = await CreateSecondaryInstanceAsync(host, "sm");
        var pmSubscriber = pmHost.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>($"{TopicName}/pm");
        var smSubscriber = smHost.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>($"{TopicName}/sm");

        var ct = TestContext.Current.CancellationToken;

        static async Task<int> ReceiveOneAsync(ISubscriber<MyItemPayload, MyItem> subscriber, CancellationToken ct)
        {
            await foreach (var envelope in subscriber.SubscribeAsync(ct))
            {
                var id = envelope.Payload.Id;
                await envelope.CompleteAsync(ct);
                return id;
            }
            throw new InvalidOperationException("No message received.");
        }

        var pmTask = ReceiveOneAsync(pmSubscriber, ct);
        var smTask = ReceiveOneAsync(smSubscriber, ct);

        // Both subscribers must be waiting before the message arrives.
        await Task.Delay(200, ct);

        await publisher.Publish(new MyItem(42)).SendAsync(ct);

        Assert.Equal(42, await pmTask);
        Assert.Equal(42, await smTask);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task AbandonedMessageIsOnlyRedeliveredToSameSubscriberGroup()
    {
        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var pmHost = await CreateSecondaryInstanceAsync(host, "pm");
        var smHost = await CreateSecondaryInstanceAsync(host, "sm");
        var ct = TestContext.Current.CancellationToken;

        var pmSubscriber = pmHost.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>($"{TopicName}/pm");
        var smSubscriber = smHost.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>($"{TopicName}/sm");

        var smReceiveCount = 0;
        using var smCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        // sm: complete every message it receives, counting total deliveries.
        var smTask = Task.Run(async () =>
        {
            try
            {
                await foreach (var envelope in smSubscriber.SubscribeAsync(smCts.Token))
                {
                    await envelope.CompleteAsync(ct);
                    if (IsOwnItem(envelope.Payload, out _))
                    {
                        Interlocked.Increment(ref smReceiveCount);
                    }
                }
            }
            catch (OperationCanceledException) { }
        }, ct);

        // pm: abandon the first delivery, complete the redelivery.
        var pmDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pmTask = Task.Run(async () =>
        {
            var deliveries = 0;
            await foreach (var envelope in pmSubscriber.SubscribeAsync(ct))
            {
                if (!IsOwnItem(envelope.Payload, out _))
                {
                    await envelope.CompleteAsync(ct);
                    continue;
                }

                deliveries++;
                if (deliveries == 1)
                {
                    await envelope.RequeueAsync(cancellationToken: ct);
                }
                else
                {
                    await envelope.CompleteAsync(ct);
                    pmDone.TrySetResult();
                    break;
                }
            }
        }, ct);

        // Give both subscribers time to register with the broker before publishing.
        await Task.Delay(200, ct);
        await publisher.Publish(OwnItem(1)).SendAsync(ct);

        // Wait until pm has completed its full abandon → redelivery → complete cycle.
        await pmDone.Task.WaitAsync(ct);

        // Give sm time to receive any spurious extras that leaked from the re-queued envelope.
        await Task.Delay(500, ct);
        await smCts.CancelAsync();
        await smTask;

        // sm should have seen exactly 1 message (the original fan-out).
        // A count of 2 indicates the abandon re-fanned the envelope to all subscriber groups.
        Assert.Equal(1, smReceiveCount);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task WithinSubscriberGroupCompetingConsumers()
    {
        const int messageCount = 20;

        var host = await CreateInstanceAsync();
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var pmHost = await CreateSecondaryInstanceAsync(host, "pm");
        var pmNode1 = pmHost.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>($"{TopicName}/pm");
        var pmNode2Host = await CreateSecondaryInstanceAsync(pmHost, "pm");
        var pmNode2 = pmNode2Host.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>($"{TopicName}/pm");

        var received1 = new ConcurrentBag<int>();
        var received2 = new ConcurrentBag<int>();
        var totalReceived = 0;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        async Task CollectAsync(ISubscriber<MyItemPayload, MyItem> subscriber, ConcurrentBag<int> bag)
        {
            try
            {
                await foreach (var envelope in subscriber.SubscribeAsync(cts.Token))
                {
                    await envelope.CompleteAsync(TestContext.Current.CancellationToken);
                    if (!IsOwnItem(envelope.Payload, out var index))
                    {
                        continue;
                    }

                    bag.Add(index);
                    if (Interlocked.Increment(ref totalReceived) >= messageCount)
                    {
                        cts.Cancel();
                    }
                }
            }
            catch (OperationCanceledException) { }
        }

        var collectTask = Task.WhenAll(
            CollectAsync(pmNode1, received1),
            CollectAsync(pmNode2, received2));

        await Task.Delay(200, TestContext.Current.CancellationToken);

        for (var i = 0; i < messageCount; i++)
        {
            await publisher.Publish(OwnItem(i)).SendAsync(TestContext.Current.CancellationToken);
        }

        await collectTask;

        var allIds = received1.Concat(received2).Order().ToList();
        Assert.Equal(Enumerable.Range(0, messageCount).ToList(), allIds);
        AssertFairDistribution(received1, received2);
    }

    /// <summary>
    /// End-to-end: a user service publishes both <see cref="UserCreated"/> and
    /// <see cref="UserDeleted"/> to its <see cref="MultiFamilyTopicName"/>; a vault subscriber
    /// wants only UserCreated; an organizations subscriber wants only UserDeleted. Each sees only
    /// its own family — on Channel because <c>ChannelTopic</c> is per-<c>TPayload</c>, on Rabbit
    /// because the routing-key binding filters at the broker, on Azure Service Bus because the
    /// subscription Correlation filter does. The publisher must stamp the family wire name on
    /// every message for any of the three stories to work.
    /// </summary>
    [Fact(Timeout = 60 * 1000)]
    public async Task EachSubscriberReceivesOnlyItsFamily()
    {
        var host = await CreateMultiFamilyInstanceAsync();
        var (userId1, email) = (Guid.NewGuid(), "alice@example.com");
        var (userId2, reason) = (Guid.NewGuid(), "requested");

        var createdPublisher = host.Services.GetRequiredKeyedService<Publisher<UserCreatedPayload, UserCreated>>(
            MessageBrokerKeys.Publisher<UserCreatedPayload>(MultiFamilyTopicName));
        var deletedPublisher = host.Services.GetRequiredKeyedService<Publisher<UserDeletedPayload, UserDeleted>>(
            MessageBrokerKeys.Publisher<UserDeletedPayload>(MultiFamilyTopicName));
        var vault = host.Services.GetRequiredKeyedService<ISubscriber<UserCreatedPayload, UserCreated>>(
            $"{MultiFamilyTopicName}/{VaultSubscription}");
        var organizations = host.Services.GetRequiredKeyedService<ISubscriber<UserDeletedPayload, UserDeleted>>(
            $"{MultiFamilyTopicName}/{OrganizationsSubscription}");

        await createdPublisher.Publish(new UserCreated(userId1, email)).SendAsync(TestContext.Current.CancellationToken);
        await deletedPublisher.Publish(new UserDeleted(userId2, reason)).SendAsync(TestContext.Current.CancellationToken);

        await foreach (var envelope in vault.SubscribeAsync(TestContext.Current.CancellationToken))
        {
            Assert.Equal(userId1, envelope.Payload.UserId);
            Assert.Equal(email, envelope.Payload.Email);
            await envelope.CompleteAsync(TestContext.Current.CancellationToken);
            break;
        }
        await foreach (var envelope in organizations.SubscribeAsync(TestContext.Current.CancellationToken))
        {
            Assert.Equal(userId2, envelope.Payload.UserId);
            Assert.Equal(reason, envelope.Payload.Reason);
            await envelope.CompleteAsync(TestContext.Current.CancellationToken);
            break;
        }
    }
}
