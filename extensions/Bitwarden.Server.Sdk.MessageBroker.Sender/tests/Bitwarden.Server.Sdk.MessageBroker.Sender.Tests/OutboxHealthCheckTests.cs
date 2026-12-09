using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using static Bitwarden.Server.Sdk.MessageBroker.Sender.Tests.OutboxTestHost;

namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class OutboxHealthCheckTests : IAsyncLifetime
{
    private readonly OutboxTestHost _outbox = new();
    private IHost _host = null!;

    public async ValueTask InitializeAsync() => _host = await BuildHealthHostAsync(_outbox);

    public ValueTask DisposeAsync() => _outbox.DisposeAsync();

    /// <summary>
    /// An instance whose backlog is counted afresh every time, with health checks.
    /// </summary>
    internal static Task<IHost> BuildHealthHostAsync(OutboxTestHost outbox) => outbox.BuildAsync(services =>
    {
        services.Configure<MessageOutboxOptions>(o => o.BacklogSampleInterval = TimeSpan.Zero);
        services.AddHealthChecks();
    });

    internal static HealthCheckRegistration Registration(IHost host) =>
        host.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations
            .Single(r => r.Name == "Message outbox (ShopContext)");

    private Task<HealthCheckResult> CheckAsync()
    {
        var registration = Registration(_host);
        return registration.Factory(_host.Services)
            .CheckHealthAsync(new HealthCheckContext { Registration = registration }, Token);
    }

    private Task InsertAsync(
        string messageId,
        DateTimeOffset dueAt,
        bool setAside = false,
        string destination = Topic,
        string? messageType = null) =>
        OutboxTestHost.InsertAsync(_host, new OutboxMessage
        {
            MessageId = messageId,
            Destination = destination,
            MessageType = messageType ?? OrderPlacedPayload.WireName,
            Body = [],
            DueAt = dueAt.ToUnixTimeMilliseconds(),
            AvailableAt = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds(),
            SetAsideAt = setAside ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : null,
        });

    [Fact]
    public async Task AnEmptyOutboxIsHealthy()
    {
        var result = await CheckAsync();

        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Equal(0L, result.Data["pending"]);
    }

    [Fact]
    public async Task AMessageSentForLaterIsNotLate()
    {
        await using (var scope = _host.Services.CreateAsyncScope())
        {
            await Sender<OrderPlacedPayload, OrderPlaced>(scope.ServiceProvider, Topic)
                .Publish(new OrderPlaced(1)).SendLaterAsync(DateTimeOffset.UtcNow.AddHours(2), Token);
            await scope.ServiceProvider.GetRequiredService<ShopContext>().SaveChangesAsync(Token);
        }

        var result = await CheckAsync();

        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Equal(0L, result.Data["pending"]);
    }

    [Fact]
    public async Task AMessageLongPastDueDegradesTheOutboxAndThenFailsIt()
    {
        // Its retries have pushed AvailableAt into the future; DueAt still says how late it is.
        await InsertAsync("late", DateTimeOffset.UtcNow.AddMinutes(-15));
        Assert.Equal(HealthStatus.Degraded, (await CheckAsync()).Status);

        await InsertAsync("later", DateTimeOffset.UtcNow.AddHours(-2));
        var result = await CheckAsync();
        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal(2L, result.Data["pending"]);
    }

    [Fact]
    public async Task AMessageSetAsideFailsTheOutbox()
    {
        await InsertAsync("set-aside", DateTimeOffset.UtcNow, setAside: true);

        var result = await CheckAsync();

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal(1L, result.Data["setAside"]);
        Assert.Equal(0L, result.Data["pending"]);
    }

    [Fact]
    public async Task AMessageOfATypeNoLongerRoutedIsNamed()
    {
        // A type this build sent once, and no longer registers: the dispatcher never claims it.
        await InsertAsync("stranded-1", DateTimeOffset.UtcNow.AddDays(-5), destination: MessageOutbox.Local, messageType: "retired.reported");
        await InsertAsync("stranded-2", DateTimeOffset.UtcNow.AddDays(-4), destination: MessageOutbox.Local, messageType: "retired.reported");

        var result = await CheckAsync();

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal(2L, result.Data["pending"]);
        Assert.Equal(2L, result.Data["unrouted"]);
        Assert.Equal(
            "2 due message(s) in ShopContext's outbox have a destination and type this build has no route for " +
            "(local retired.reported), so it won't send them; the oldest is 5.00:00:00 late. Register a route for " +
            "them, or delete them if no build sends that type any more.",
            ToTheMinute(result.Description));
    }

    [Fact]
    public async Task AMessageOfAnotherDestinationsTypeIsNamed()
    {
        // The type is routed, but to the topic only: a row for the queue is never claimed.
        await InsertAsync("misrouted", DateTimeOffset.UtcNow.AddMinutes(-15), destination: Queue);

        var result = await CheckAsync();

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Equal(
            $"1 due message(s) in ShopContext's outbox have a destination and type this build has no route for " +
            $"({Queue} {OrderPlacedPayload.WireName}), so it won't send them; the oldest is 0.00:15:00 late. Register a " +
            "route for them, or delete them if no build sends that type any more.",
            ToTheMinute(result.Description));
    }

    [Fact]
    public async Task AMessageANewerBuildSendsIsNotReportedWhileItIsYoung()
    {
        // During a rolling deploy a newer build writes a type this one doesn't know, and sends it.
        await InsertAsync("newer", DateTimeOffset.UtcNow.AddSeconds(-5), destination: Topic, messageType: "newer.type");

        var result = await CheckAsync();

        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Null(result.Description);
        Assert.Equal(0L, result.Data["unrouted"]);
    }

    [Fact]
    public async Task AYoungMessageANewerBuildSendsIsNotNamedWithAStrandedOne()
    {
        await InsertAsync("stranded", DateTimeOffset.UtcNow.AddDays(-2), destination: MessageOutbox.Local, messageType: "retired.reported");
        await InsertAsync("newer", DateTimeOffset.UtcNow.AddSeconds(-5), destination: Topic, messageType: "newer.type");

        var result = await CheckAsync();

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal(1L, result.Data["unrouted"]);
        Assert.Equal(
            "1 due message(s) in ShopContext's outbox have a destination and type this build has no route for " +
            "(local retired.reported), so it won't send them; the oldest is 2.00:00:00 late. Register a route for " +
            "them, or delete them if no build sends that type any more.",
            ToTheMinute(result.Description));
    }

    [Fact]
    public async Task LateRoutedAndUnroutedMessagesAreReportedApart()
    {
        await InsertAsync("stranded", DateTimeOffset.UtcNow.AddDays(-2), destination: MessageOutbox.Local, messageType: "retired.reported");
        await InsertAsync("late", DateTimeOffset.UtcNow.AddMinutes(-15));

        var result = await CheckAsync();

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal(
            "1 due message(s) in ShopContext's outbox have a destination and type this build has no route for " +
            "(local retired.reported), so it won't send them; the oldest is 2.00:00:00 late. Register a route for " +
            "them, or delete them if no build sends that type any more. " +
            "1 message(s) are due in ShopContext's outbox; the oldest is 0.00:15:00 late.",
            ToTheMinute(result.Description));
    }

    [Fact]
    public async Task OnlyARoutedMessageThatIsLateIsReportedAsDue()
    {
        await InsertAsync("stranded", DateTimeOffset.UtcNow.AddMinutes(-15), destination: MessageOutbox.Local, messageType: "retired.reported");
        await InsertAsync("on-time", DateTimeOffset.UtcNow.AddSeconds(-5));

        var result = await CheckAsync();

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Equal(
            "1 due message(s) in ShopContext's outbox have a destination and type this build has no route for " +
            "(local retired.reported), so it won't send them; the oldest is 0.00:15:00 late. Register a route for " +
            "them, or delete them if no build sends that type any more.",
            ToTheMinute(result.Description));
    }

    /// <summary>
    /// The description with each lateness's seconds zeroed, as the clock moves on between insert and check.
    /// </summary>
    internal static string? ToTheMinute(string? description) =>
        description is null ? null : System.Text.RegularExpressions.Regex.Replace(description, @"(\d+\.\d\d:\d\d):\d\d(\.\d+)? late", "$1:00 late");
}
