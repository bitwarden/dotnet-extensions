using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

/// <summary>
/// Services in one process, sending to each other through <see cref="InProcessMessaging"/> without a broker: a sending
/// service's outbox keeps each message until every receiving service has handled it.
/// </summary>
public sealed class InProcessDeliveryTests : IAsyncLifetime
{
    private const string Topic = "shop.events";
    private const string Queue = "mail.commands";

    private readonly InProcessMessaging _messaging = new();

    // Several hosts poll one outbox at once, so each context opens its own connection to one shared in-memory database:
    // a SqliteConnection can't be used from two threads. This one stays open so the database outlives every context.
    private readonly string _database = $"DataSource=in-process-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
    private readonly SqliteConnection _connection;

    public InProcessDeliveryTests() => _connection = new SqliteConnection(_database);
    private readonly List<IHost> _hosts = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _connection.OpenAsync(Token);

    public async ValueTask DisposeAsync()
    {
        foreach (var host in _hosts)
        {
            await host.StopAsync();
            host.Dispose();
        }
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task AnEvent_ReachesEverySubscribingService_ThenLeavesTheOutbox()
    {
        var billing = await ReceiverAsync("billing");
        var audit = await ReceiverAsync("audit");
        var shop = await SenderAsync();

        await PlaceOrderAsync(shop, 7, "placed-7");

        await WaitUntilAsync(async () => (await RowsAsync(shop)).Count == 0);
        Assert.Equal([("placed-7", 1)], Script(billing).Handled);
        Assert.Equal([("placed-7", 1)], Script(audit).Handled);
    }

    // As a broker binds each subscription to the families it declared, an event reaches only the subscriptions to its
    // family, even on a topic that carries several: another family's subscriber neither sees it nor dead-letters it.
    [Fact]
    public async Task AnEvent_ReachesOnlyTheSubscriptionsToItsFamily()
    {
        var billing = await ReceiverAsync("billing");
        var refunds = await ReceiverAsync("refunds", takesRefunds: true);
        var shop = await SenderAsync();

        await PlaceOrderAsync(shop, 15, "placed-15");
        await SendAsync<RefundIssuedPayload, RefundIssued>(shop, new RefundIssued(15), "refund-15");

        await WaitUntilAsync(async () => (await RowsAsync(shop)).Count == 0);
        Assert.Equal([("placed-15", 1)], Script(billing).Handled);
        Assert.Equal([("refund-15", 1)], Script(refunds).Handled);
    }

    [Fact]
    public async Task ACommand_ReachesTheServiceThatConsumesItsQueue()
    {
        var mail = await ReceiverAsync("billing", consumesCommands: true);
        var shop = await SenderAsync();

        await SendAsync<SendReceiptPayload, SendReceipt>(shop, new SendReceipt(8), "receipt-8");

        await WaitUntilAsync(async () => (await RowsAsync(shop)).Count == 0);
        Assert.Equal([("receipt-8", 1)], Script(mail).Commands);
    }

    // Only the subscriber that failed is sent it again; the one that handled it isn't.
    [Fact]
    public async Task ASubscriberThatFails_IsSentItAgainLater_AndOnlyIt()
    {
        var billing = await ReceiverAsync("billing", failures: 1, maxDeliveries: 3);
        var audit = await ReceiverAsync("audit");
        var shop = await SenderAsync();

        await PlaceOrderAsync(shop, 9, "placed-9");
        await WaitUntilAsync(async () => (await RowsAsync(shop)).SingleOrDefault()?.Attempts == 1);
        await MakeDueAsync(shop);

        await WaitUntilAsync(async () => (await RowsAsync(shop)).Count == 0);
        Assert.Equal([("placed-9", 1), ("placed-9", 2)], Script(billing).Handled);
        Assert.Equal([("placed-9", 1)], Script(audit).Handled);
    }

    // The sender's outbox decides when to try again; the consumer's own retry delay would hold the sender meanwhile.
    [Fact]
    public async Task ASubscriberThatFails_DoesNotHoldTheSenderForItsRetryDelay()
    {
        await ReceiverAsync("billing", failures: 1, maxDeliveries: 3, retryDelay: TimeSpan.FromMinutes(10));
        var shop = await SenderAsync();

        await PlaceOrderAsync(shop, 10, "placed-10");

        await WaitUntilAsync(async () => (await RowsAsync(shop)).SingleOrDefault()?.Attempts == 1);
    }

    // As a broker's dead-letter queue keeps it, the outbox keeps it for investigation, and every other subscriber has it.
    [Fact]
    public async Task ASubscriberThatDeadLettersIt_SetsItAside_AfterEveryOtherHasHandledIt()
    {
        var billing = await ReceiverAsync("billing", failures: 1, maxDeliveries: 1);
        var audit = await ReceiverAsync("audit");
        var shop = await SenderAsync();

        await PlaceOrderAsync(shop, 11, "placed-11");

        await WaitUntilAsync(async () => (await RowsAsync(shop)).SingleOrDefault()?.SetAsideAt is not null);
        Assert.Equal([("placed-11", 1)], Script(billing).Handled);
        Assert.Equal([("placed-11", 1)], Script(audit).Handled);
    }

    // A sending service that stops before a receiver has handled the message leaves it in its outbox, and sends it when
    // it starts again: nothing that was sent is lost with the process.
    [Fact]
    public async Task AMessageNotYetHandled_WhenTheSenderStops_IsSentWhenItStartsAgain()
    {
        var billing = await ReceiverAsync("billing", start: false);
        var shop = await SenderAsync();
        await PlaceOrderAsync(shop, 12, "placed-12");
        await Task.Delay(300, Token);
        await shop.StopAsync(Token);
        Assert.Single(await RowsAsync(shop));

        await billing.StartAsync(Token);
        var restarted = await SenderAsync();

        await WaitUntilAsync(async () => (await RowsAsync(restarted)).Count == 0);
        Assert.Contains(("placed-12", 1), Script(billing).Handled);
    }

    // As a broker refuses a command to a queue that doesn't exist, the outbox keeps it until a service consumes the queue.
    [Fact]
    public async Task ACommandToAQueueNoServiceConsumes_StaysInTheOutbox()
    {
        var shop = await SenderAsync();

        await SendAsync<SendReceiptPayload, SendReceipt>(shop, new SendReceipt(13), "receipt-13");

        await WaitUntilAsync(async () => (await RowsAsync(shop)).SingleOrDefault() is { Attempts: >= 1, SetAsideAt: null });
    }

    // A receiver that holds the message past the send timeout doesn't hold the sender's outbox: the message waits there
    // and the one behind it is sent. Once the receiver settles it, the outbox's next send completes without handing the
    // message over a second time.
    [Fact]
    public async Task AReceiverThatDoesNotSettleInTime_LeavesItInTheOutbox_AndTheNextMessageIsSent()
    {
        _messaging.SendTimeout = TimeSpan.FromMilliseconds(200);
        var billing = await ReceiverAsync("billing", hold: true);
        var mail = await ReceiverAsync("audit", consumesCommands: true);
        var shop = await SenderAsync();

        await PlaceOrderAsync(shop, 14, "placed-14");
        await WaitUntilAsync(async () => (await RowsAsync(shop)).SingleOrDefault()?.Attempts == 1);
        await SendAsync<SendReceiptPayload, SendReceipt>(shop, new SendReceipt(14), "receipt-14");

        await WaitUntilAsync(() => Task.FromResult(Script(mail).Commands.Contains(("receipt-14", 1))));
        Assert.Equal("placed-14", Assert.Single(await RowsAsync(shop)).MessageId);

        Script(billing).Hold.Release();
        await MakeDueAsync(shop);

        await WaitUntilAsync(async () => (await RowsAsync(shop)).Count == 0);
        Assert.Equal([("placed-14", 1)], Script(billing).Handled);
    }

    [Fact]
    public void SendTimeout_OfZero_IsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _messaging.SendTimeout = TimeSpan.Zero);
    }

    [Fact]
    public void AddInProcessMessaging_WithAnotherProcesssMessaging_IsRefused()
    {
        var services = new ServiceCollection().AddInProcessMessaging(_messaging);

        var refused = Assert.Throws<InvalidOperationException>(() => services.AddInProcessMessaging(new InProcessMessaging()));

        Assert.Equal("This service already sends through another process's in-process messaging.", refused.Message);
    }

    private async Task<IHost> SenderAsync()
    {
        var host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddDbContext<ShopContext>(o => o.UseSqlite(_database));
                services.AddOutboxPublisher<OrderPlacedPayload, OrderPlaced, ShopContext>(Topic);
                services.AddOutboxPublisher<RefundIssuedPayload, RefundIssued, ShopContext>(Topic);
                services.AddOutboxCommandSender<SendReceiptPayload, SendReceipt, ShopContext>(Queue);
                services.Configure<MessageOutboxOptions>(o => o.PollInterval = TimeSpan.FromMilliseconds(50));
                services.AddInProcessMessaging(_messaging);
            })
            .Build();
        _hosts.Add(host);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ShopContext>().Database.EnsureCreatedAsync(Token);
        }

        await host.StartAsync(Token);
        return host;
    }

    private async Task<IHost> ReceiverAsync(
        string subscription, int failures = 0, int maxDeliveries = 1, TimeSpan? retryDelay = null, bool consumesCommands = false,
        bool start = true, bool hold = false, bool takesRefunds = false)
    {
        var host = new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton(new ReceiverScript(failures, hold));
                void Retry(ConsumerRetryOptions retry)
                {
                    retry.MaxDeliveries = maxDeliveries;
                    retry.RetryDelay = retryDelay ?? TimeSpan.Zero;
                    retry.MaxRetryDelay = retryDelay ?? retry.MaxRetryDelay;
                }

                if (takesRefunds)
                {
                    services.AddMessageConsumer<RefundIssuedPayload, RefundIssued, ScriptedRefundConsumer>(Topic, subscription, Retry);
                }
                else
                {
                    services.AddMessageConsumer<OrderPlacedPayload, OrderPlaced, ScriptedOrderConsumer>(Topic, subscription, Retry);
                }
                if (consumesCommands)
                {
                    services.AddCommandConsumer<SendReceiptPayload, SendReceipt, ScriptedReceiptConsumer>(Queue);
                }

                services.AddInProcessMessaging(_messaging);
            })
            .Build();
        _hosts.Add(host);
        if (start)
        {
            await host.StartAsync(Token);
        }

        return host;
    }

    private static ReceiverScript Script(IHost host) => host.Services.GetRequiredService<ReceiverScript>();

    private static async Task PlaceOrderAsync(IHost host, int orderId, string messageId)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ShopContext>();
        database.Orders.Add(new Order { Id = orderId });
        await scope.ServiceProvider.GetRequiredService<IOutboxSender>()
            .SendAsync<OrderPlacedPayload, OrderPlaced>(new OrderPlaced(orderId), messageId, cancellationToken: Token);
        await database.SaveChangesAsync(Token);
    }

    private static async Task SendAsync<TPayload, TCeiling>(IHost host, TCeiling message, string messageId)
        where TPayload : PayloadCeiling<TPayload, TCeiling>, IPayloadVariants<TPayload>, IPayloadWireName<TPayload>
        where TCeiling : Payload<TPayload>.ICeiling, Payload<TPayload>.IReachesFloor
    {
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IOutboxSender>()
            .SendAsync<TPayload, TCeiling>(message, messageId, cancellationToken: Token);
        await scope.ServiceProvider.GetRequiredService<ShopContext>().SaveChangesAsync(Token);
    }

    private static async Task<List<OutboxMessage>> RowsAsync(IHost host)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ShopContext>().Set<OutboxMessage>().AsNoTracking().ToListAsync(Token);
    }

    private static async Task MakeDueAsync(IHost host)
    {
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ShopContext>().Set<OutboxMessage>()
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.AvailableAt, 0L), Token);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition never held.");
            await Task.Delay(50, Token);
        }
    }

    /// <summary>
    /// What one receiving service handled, failing its first <c>failures</c> deliveries, and with <c>hold</c>, keeping
    /// each event unsettled until <see cref="Hold"/> is released.
    /// </summary>
    public sealed class ReceiverScript(int failures, bool hold)
    {
        private int _failures = failures;

        public SemaphoreSlim Hold { get; } = new(hold ? 0 : int.MaxValue);

        public ConcurrentQueue<(string MessageId, int DeliveryCount)> Handled { get; } = new();

        public ConcurrentQueue<(string MessageId, int DeliveryCount)> Commands { get; } = new();

        public void Handle(string messageId, int deliveryCount, ConcurrentQueue<(string, int)> into)
        {
            into.Enqueue((messageId, deliveryCount));
            if (Interlocked.Decrement(ref _failures) >= 0)
            {
                throw new InvalidOperationException("Failing as scripted.");
            }
        }
    }

    public sealed class ScriptedOrderConsumer(ReceiverScript script) : IMessageConsumer<OrderPlacedPayload, OrderPlaced>
    {
        public async Task HandleAsync(Envelope<OrderPlacedPayload, OrderPlaced> envelope, CancellationToken cancellationToken)
        {
            script.Handle(envelope.MessageId, envelope.DeliveryCount, script.Handled);
            await script.Hold.WaitAsync(cancellationToken);
        }
    }

    public sealed class ScriptedRefundConsumer(ReceiverScript script) : IMessageConsumer<RefundIssuedPayload, RefundIssued>
    {
        public Task HandleAsync(Envelope<RefundIssuedPayload, RefundIssued> envelope, CancellationToken cancellationToken)
        {
            script.Handle(envelope.MessageId, envelope.DeliveryCount, script.Handled);
            return Task.CompletedTask;
        }
    }

    public sealed class ScriptedReceiptConsumer(ReceiverScript script) : IMessageConsumer<SendReceiptPayload, SendReceipt>
    {
        public Task HandleAsync(Envelope<SendReceiptPayload, SendReceipt> envelope, CancellationToken cancellationToken)
        {
            script.Handle(envelope.MessageId, envelope.DeliveryCount, script.Commands);
            return Task.CompletedTask;
        }
    }
}
