using System.Buffers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

[Collection("InMemory")]
public class ChannelEscrowTests
{
    private static byte[] SerializeWithTheTopicsSerializer(IHost host, MyItem variant)
    {
        var serializer = host.Services.GetRequiredKeyedService<IMessageSerializer>(MessageBrokerKeys.Publisher<MyItemPayload>("test"));
        var buffer = new ArrayBufferWriter<byte>();
        serializer.SerializeVariants<MyItemPayload>([variant], buffer);
        return buffer.WrittenMemory.ToArray();
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task UnconsumedMessagesAreEscrowedOnShutdown()
    {
        const int messageCount = 5;
        var escrow = new InMemoryEscrowStore();

        var host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddPublisher<MyItemPayload, MyItem>("test");
                services.AddKeyedSingleton<ISubscriber<MyItemPayload, MyItem>>("test/group", (_, _) => new NeverYieldingSubscriber());
                services.AddMessageConsumer<MyItemPayload, MyItem, UnreachedConsumer>("test", "group");
                services.AddSingleton<IMessageEscrowStore>(escrow);
                services.AddOptions<MessagingOptions>().BindConfiguration("");
            })
            .Build();

        await host.StartAsync(TestContext.Current.CancellationToken);

        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(MessageBrokerKeys.Publisher<MyItemPayload>("test"));
        for (var i = 0; i < messageCount; i++)
        {
            await publisher.Publish(new MyItem(i)).SendAsync(TestContext.Current.CancellationToken);
        }

        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(messageCount, escrow.TotalCount);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task EscrowedMessagesAreRecoveredOnRestart()
    {
        const int messageCount = 5;
        var escrow = new InMemoryEscrowStore();

        // First host: publish messages but block the consumer so they stay in the channel.
        var host1 = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddPublisher<MyItemPayload, MyItem>("test");
                services.AddKeyedSingleton<ISubscriber<MyItemPayload, MyItem>>("test/group", (_, _) => new NeverYieldingSubscriber());
                services.AddMessageConsumer<MyItemPayload, MyItem, UnreachedConsumer>("test", "group");
                services.AddSingleton<IMessageEscrowStore>(escrow);
                services.AddOptions<MessagingOptions>().BindConfiguration("");
            })
            .Build();

        await host1.StartAsync(TestContext.Current.CancellationToken);

        var publisher = host1.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(MessageBrokerKeys.Publisher<MyItemPayload>("test"));
        for (var i = 0; i < messageCount; i++)
        {
            await publisher.Publish(new MyItem(i)).SendAsync(TestContext.Current.CancellationToken);
        }

        await host1.StopAsync(TestContext.Current.CancellationToken);

        // All messages must have been escrowed.
        Assert.Equal(messageCount, escrow.TotalCount);

        // Second host: escrow recovery re-injects messages; the recording consumer receives them.
        var state = new RecordingState();
        var host2 = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddPublisher<MyItemPayload, MyItem>("test");
                services.AddMessageConsumer<MyItemPayload, MyItem, RecordingConsumer>("test", "group");
                services.AddSingleton(state);
                services.AddSingleton<IMessageEscrowStore>(escrow);
                services.AddOptions<MessagingOptions>().BindConfiguration("");
            })
            .Build();

        await host2.StartAsync(TestContext.Current.CancellationToken);

        for (var i = 0; i < messageCount; i++)
        {
            await state.Received.WaitAsync(TestContext.Current.CancellationToken);
        }

        await host2.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(Enumerable.Range(0, messageCount).ToList(), state.Ids.Order().ToList());
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task FallsBackToLogWhenNoPrimaryStoreIsRegistered()
    {
        const int messageCount = 3;

        var host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddPublisher<MyItemPayload, MyItem>("test");
                services.AddKeyedSingleton<ISubscriber<MyItemPayload, MyItem>>("test/group", (_, _) => new NeverYieldingSubscriber());
                services.AddMessageConsumer<MyItemPayload, MyItem, UnreachedConsumer>("test", "group");
                services.AddOptions<MessagingOptions>().BindConfiguration("");
            })
            .Build();

        await host.StartAsync(TestContext.Current.CancellationToken);

        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(MessageBrokerKeys.Publisher<MyItemPayload>("test"));
        for (var i = 0; i < messageCount; i++)
        {
            await publisher.Publish(new MyItem(i)).SendAsync(TestContext.Current.CancellationToken);
        }

        // Must complete without throwing even though there is no escrow store.
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task RecoveryIsSkippedWhenEscrowStoreThrowsOnRead()
    {
        var host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddPublisher<MyItemPayload, MyItem>("test");
                services.AddKeyedSingleton<ISubscriber<MyItemPayload, MyItem>>("test/group", (_, _) => new NeverYieldingSubscriber());
                services.AddMessageConsumer<MyItemPayload, MyItem, UnreachedConsumer>("test", "group");
                services.AddSingleton<IMessageEscrowStore>(new ThrowingOnReadEscrowStore());
                services.AddOptions<MessagingOptions>().BindConfiguration("");
            })
            .Build();

        // Must start without throwing even though the escrow store throws on ReadAndClearAsync.
        await host.StartAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task CorruptEscrowedPayloadIsSkippedDuringRecovery()
    {
        const string escrowKey = "test/group";
        var escrow = new InMemoryEscrowStore();

        var state = new RecordingState();
        var host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddPublisher<MyItemPayload, MyItem>("test");
                services.AddMessageConsumer<MyItemPayload, MyItem, RecordingConsumer>("test", "group");
                services.AddSingleton(state);
                services.AddSingleton<IMessageEscrowStore>(escrow);
                services.AddOptions<MessagingOptions>().BindConfiguration("");
            })
            .Build();

        var validPayload = SerializeWithTheTopicsSerializer(host, new MyItem(99));
        await escrow.WriteAsync(escrowKey, [
            new EscrowedMessage(Guid.NewGuid().ToString(), null, 1, "NOT_VALID_JSON"u8.ToArray()),
            new EscrowedMessage(Guid.NewGuid().ToString(), null, 1, validPayload),
        ], TestContext.Current.CancellationToken);

        await host.StartAsync(TestContext.Current.CancellationToken);
        await state.Received.WaitAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal([99], state.Ids);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task NullEscrowedMessageIsSkippedDuringRecovery()
    {
        const string escrowKey = "test/group";
        var escrow = new InMemoryEscrowStore();

        var state = new RecordingState();
        var host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddPublisher<MyItemPayload, MyItem>("test");
                services.AddMessageConsumer<MyItemPayload, MyItem, RecordingConsumer>("test", "group");
                services.AddSingleton(state);
                services.AddSingleton<IMessageEscrowStore>(escrow);
                services.AddOptions<MessagingOptions>().BindConfiguration("");
            })
            .Build();

        var validPayload = SerializeWithTheTopicsSerializer(host, new MyItem(77));
        await escrow.WriteAsync(escrowKey, [
            new EscrowedMessage(Guid.NewGuid().ToString(), null, 1, "null"u8.ToArray()),
            new EscrowedMessage(Guid.NewGuid().ToString(), null, 1, validPayload),
        ], TestContext.Current.CancellationToken);

        await host.StartAsync(TestContext.Current.CancellationToken);
        await state.Received.WaitAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal([77], state.Ids);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task EscrowFallsBackToLogWhenStoreThrowsOnWrite()
    {
        const int messageCount = 3;

        var host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddPublisher<MyItemPayload, MyItem>("test");
                services.AddKeyedSingleton<ISubscriber<MyItemPayload, MyItem>>("test/group", (_, _) => new NeverYieldingSubscriber());
                services.AddMessageConsumer<MyItemPayload, MyItem, UnreachedConsumer>("test", "group");
                services.AddSingleton<IMessageEscrowStore>(new ThrowingOnWriteEscrowStore());
                services.AddOptions<MessagingOptions>().BindConfiguration("");
            })
            .Build();

        await host.StartAsync(TestContext.Current.CancellationToken);

        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(MessageBrokerKeys.Publisher<MyItemPayload>("test"));
        for (var i = 0; i < messageCount; i++)
        {
            await publisher.Publish(new MyItem(i)).SendAsync(TestContext.Current.CancellationToken);
        }

        // Must complete without throwing even though the store throws on WriteAsync.
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task EscrowServiceSkipsWhenExternalBackendIsConfigured()
    {
        // Use an unreachable URI so the RabbitConnection fails in the background without
        // throwing from StartAsync (resilient startup).
        var host = new HostBuilder()
            .ConfigureAppConfiguration(c => c.AddInMemoryCollection(
                new Dictionary<string, string?> { { "RabbitUri", "amqp://guest:guest@localhost:1/" }, { "VerifyTopologyAtStartup", "false" } }))
            .ConfigureServices(services =>
            {
                services.AddKeyedSingleton<ISubscriber<MyItemPayload, MyItem>>("test/group", (_, _) => new NeverYieldingSubscriber());
                services.AddMessageConsumer<MyItemPayload, MyItem, UnreachedConsumer>("test", "group");
                services.AddOptions<MessagingOptions>().BindConfiguration("");
            })
            .Build();

        // Both ChannelEscrowService and ChannelConsumerValidationService must return early
        // when an external backend is configured.
        await host.StartAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task EscrowSerializationFailureIsDiscardedOnShutdown()
    {
        var host = new HostBuilder()
            .ConfigureServices(services =>
            {
                // Register before AddPublisher so the TryAdd inside AddPublisher is a no-op.
                services.AddKeyedSingleton<IMessageSerializer>(MessageBrokerKeys.Publisher<MyItemPayload>("test"),
                    (_, _) => new ThrowingOnSerializeSerializer());
                services.AddPublisher<MyItemPayload, MyItem>("test");
                services.AddKeyedSingleton<ISubscriber<MyItemPayload, MyItem>>("test/group", (_, _) => new NeverYieldingSubscriber());
                services.AddMessageConsumer<MyItemPayload, MyItem, UnreachedConsumer>("test", "group");
                services.AddOptions<MessagingOptions>().BindConfiguration("");
            })
            .Build();

        await host.StartAsync(TestContext.Current.CancellationToken);

        // ChannelPublisher writes the message directly to the channel without serializing;
        // serialization only happens in ChannelEscrowService.StopAsync when draining.
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(MessageBrokerKeys.Publisher<MyItemPayload>("test"));
        await publisher.Publish(new MyItem(1)).SendAsync(TestContext.Current.CancellationToken);

        // StopAsync drains the channel, calls Serialize → throws → caught and logged.
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    // ---------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------

    private sealed class InMemoryEscrowStore : IMessageEscrowStore
    {
        private readonly Dictionary<string, List<EscrowedMessage>> _store = new();

        public int TotalCount => _store.Values.Sum(v => v.Count);

        public Task WriteAsync(string key, IReadOnlyList<EscrowedMessage> messages, CancellationToken cancellationToken = default)
        {
            if (!_store.TryGetValue(key, out var existing))
            {
                _store[key] = existing = [];
            }

            existing.AddRange(messages);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<EscrowedMessage>> ReadAndClearAsync(string key, CancellationToken cancellationToken = default)
        {
            if (_store.TryGetValue(key, out var messages))
            {
                _store.Remove(key);
                return Task.FromResult<IReadOnlyList<EscrowedMessage>>(messages);
            }
            return Task.FromResult<IReadOnlyList<EscrowedMessage>>([]);
        }
    }

    private sealed class NeverYieldingSubscriber : ISubscriber<MyItemPayload, MyItem>
    {
        public async IAsyncEnumerable<Envelope<MyItemPayload, MyItem>> SubscribeAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            try { await Task.Delay(Timeout.Infinite, cancellationToken); }
            catch (OperationCanceledException) { }
            yield break;
        }
    }

    private sealed class UnreachedConsumer : IMessageConsumer<MyItemPayload, MyItem>
    {
        public Task HandleAsync(Envelope<MyItemPayload, MyItem> envelope, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    private sealed class RecordingState
    {
        public List<int> Ids { get; } = [];
        public SemaphoreSlim Received { get; } = new(0, int.MaxValue);
    }

    private sealed class RecordingConsumer(RecordingState state) : IMessageConsumer<MyItemPayload, MyItem>
    {
        public Task HandleAsync(Envelope<MyItemPayload, MyItem> envelope, CancellationToken cancellationToken)
        {
            state.Ids.Add(envelope.Payload.Id);
            state.Received.Release();
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingOnReadEscrowStore : IMessageEscrowStore
    {
        public Task<IReadOnlyList<EscrowedMessage>> ReadAndClearAsync(string key, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("simulated read failure");

        public Task WriteAsync(string key, IReadOnlyList<EscrowedMessage> messages, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class ThrowingOnWriteEscrowStore : IMessageEscrowStore
    {
        public Task<IReadOnlyList<EscrowedMessage>> ReadAndClearAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EscrowedMessage>>([]);

        public Task WriteAsync(string key, IReadOnlyList<EscrowedMessage> messages, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("simulated write failure");
    }

    private sealed class ThrowingOnSerializeSerializer : IMessageSerializer
    {
        public void SerializeVariants<TPayload>(
            IEnumerable<Payload<TPayload>.IVariant> variants,
            IBufferWriter<byte> destination)
            where TPayload : Payload<TPayload>, IPayloadVariants<TPayload> =>
            throw new InvalidOperationException("simulated serialization failure");

        public IReadOnlyList<Payload<TPayload>.IVariant> DeserializeVariants<TPayload>(
            ReadOnlySpan<byte> source)
            where TPayload : Payload<TPayload>, IPayloadVariants<TPayload> => [];
    }
}
