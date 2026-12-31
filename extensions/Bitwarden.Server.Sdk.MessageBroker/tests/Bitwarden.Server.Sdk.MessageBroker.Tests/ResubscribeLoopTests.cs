using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public class ResubscribeLoopTests
{
    private readonly FakeLogger _logger = new();
    private readonly FakeTimeProvider _time = new();

    private List<TimeSpan> Waits() =>
        [.. _logger.Collector.GetSnapshot()
            .Where(record => record.Level == LogLevel.Warning)
            .Select(record => TimeSpan.Parse(record.StructuredState!.Single(pair => pair.Key == "Delay").Value!))];

    private async Task WaitForWaitsAsync(int count)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (Waits().Count < count)
        {
            Assert.True(DateTime.UtcNow < deadline, $"Waited for {count} failed attempts; saw {Waits().Count}.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private Task RunAsync(Func<Action, CancellationToken, Task> receiveAsync, CancellationToken stoppingToken) =>
        ResubscribeLoop.RunAsync(
            (_, onMessage, token) => receiveAsync(onMessage, token), _logger, "topic/subscription",
            new SubscriptionReadiness(), null, _time, stoppingToken);

    private static TopologyGate ClosedGate() => new(
        Options.Create(new MessagingOptions { RabbitUri = "amqp://localhost/", AutoProvisionTopology = true }),
        new ServiceCollection().BuildServiceProvider());

    private Task RunBehindAsync(TopologyGate topology, TaskCompletionSource attempted, CancellationToken stoppingToken) =>
        ResubscribeLoop.RunAsync(
            (_, _, token) =>
            {
                attempted.TrySetResult();
                return Task.Delay(Timeout.Infinite, token);
            },
            _logger, "topic/subscription", new SubscriptionReadiness(), topology, _time, stoppingToken);

    [Fact]
    public async Task AClosedTopologyGate_HoldsTheFirstAttemptUntilItOpens()
    {
        using var stopping = new CancellationTokenSource();
        var topology = ClosedGate();
        var attempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loop = RunBehindAsync(topology, attempted, stopping.Token);

        Assert.False(attempted.Task.IsCompleted);

        topology.Open();
        await attempted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await stopping.CancelAsync();
        await loop.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task OpeningOneSource_ReleasesOnlyItsOwnConsumer()
    {
        using var stopping = new CancellationTokenSource();
        var topology = ClosedGate();
        var attempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var other = topology.WaitAsync("topic/other", stopping.Token);
        var loop = RunBehindAsync(topology, attempted, stopping.Token);

        topology.Open("topic/subscription");
        await attempted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.False(other.IsCompleted);
        await stopping.CancelAsync();
        await loop.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AHostStoppingBehindAClosedTopologyGate_EndsTheLoopWithoutAnAttempt()
    {
        using var stopping = new CancellationTokenSource();
        var attempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loop = RunBehindAsync(ClosedGate(), attempted, stopping.Token);

        await stopping.CancelAsync();
        await loop.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.False(attempted.Task.IsCompleted);
    }

    [Fact]
    public async Task EachFailureInARowDoublesTheWait_UpToThirtySeconds()
    {
        using var stopping = new CancellationTokenSource();
        var loop = RunAsync((_, _) => throw new InvalidOperationException("broker gone"), stopping.Token);

        var expected = new[] { 1, 2, 4, 8, 16, 30, 30 }.Select(seconds => TimeSpan.FromSeconds(seconds)).ToArray();
        for (var i = 0; i < expected.Length; i++)
        {
            await WaitForWaitsAsync(i + 1);
            _time.Advance(expected[i]);
        }

        Assert.Equal(expected, Waits().Take(expected.Length));
        await stopping.CancelAsync();
        await loop.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AMessageResetsTheWait()
    {
        using var stopping = new CancellationTokenSource();
        var attempts = 0;
        var loop = RunAsync((onMessage, _) =>
        {
            if (++attempts == 3)
            {
                onMessage();
            }

            throw new InvalidOperationException("broker gone");
        }, stopping.Token);

        for (var i = 1; i <= 3; i++)
        {
            await WaitForWaitsAsync(i);
            _time.Advance(Waits()[i - 1]);
        }

        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1)], Waits().Take(3));
        await stopping.CancelAsync();
        await loop.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task StreamThatFailsAfterSubscribing_IsReportedFailingUntilItSubscribesAgain()
    {
        using var stopping = new CancellationTokenSource();
        var readiness = new SubscriptionReadiness();
        readiness.Expect("topic/subscription");
        var attempts = 0;
        var subscribedAgain = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loop = ResubscribeLoop.RunAsync(
            async (onSubscribed, _, token) =>
            {
                onSubscribed();
                if (++attempts == 1)
                {
                    throw new InvalidOperationException("broker gone");
                }

                subscribedAgain.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            },
            _logger, "topic/subscription", readiness, null, _time, stopping.Token);

        await WaitForWaitsAsync(1);
        var failing = readiness.Check();
        Assert.Equal(HealthStatus.Degraded, failing.Status);
        Assert.Equal("'topic/subscription' cannot receive from the message broker, and is trying again.", failing.Description);

        _time.Advance(ResubscribeLoop.InitialDelay);
        await subscribedAgain.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(HealthStatus.Healthy, readiness.Check().Status);

        await stopping.CancelAsync();
        await loop.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AStreamThatEndsWithoutFailing_EndsTheLoop()
    {
        var attempts = 0;
        await RunAsync((_, _) => { attempts++; return Task.CompletedTask; }, TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(1, attempts);
        Assert.Empty(Waits());
    }

    [Fact]
    public async Task StoppingDuringTheWait_EndsTheLoop()
    {
        using var stopping = new CancellationTokenSource();
        var loop = RunAsync((_, _) => throw new InvalidOperationException("broker gone"), stopping.Token);
        await WaitForWaitsAsync(1);

        await stopping.CancelAsync();

        await loop.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Single(Waits());
    }
}
