using Bitwarden.Server.Sdk.CryptoPrimitives;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using static Bitwarden.Server.Sdk.RateLimiting.Tests.RedisRateLimitCountersTests;

namespace Bitwarden.Server.Sdk.RateLimiting.Tests;

/// <summary>
/// The Redis failure threshold with its default settings, against a Redis double, so it runs without a container.
/// </summary>
public sealed class RedisRateLimitCountersThresholdTests
{
    // By default 10 failures within 120 seconds set Redis aside, and the window runs from the first failure, not the
    // last.
    [Fact]
    public async Task ByDefault_TenFailuresSetRedisAside_AndTheWindowRunsFromTheFirst()
    {
        var time = new FakeTimeProvider();
        var failing = FailingRedis.Create();
        using var counters = new RedisRateLimitCounters(
            () => Task.FromResult(failing),
            "svc",
            new CacheSecret(Enumerable.Repeat((byte)1, CacheSecret.Length).ToArray()),
            new DistributedIpRateLimitingOptions(),
            time,
            NullLogger<RedisRateLimitCounters>.Instance);

        await Count(counters);
        time.Advance(TimeSpan.FromSeconds(100));
        for (var failure = 0; failure < 9; failure++)
        {
            await Count(counters);
        }

        Assert.Equal(10, ((FailingRedis)(object)failing).Calls);

        await Count(counters);
        Assert.Equal(10, ((FailingRedis)(object)failing).Calls);

        // 121 seconds after the first failure, and only 21 after the last: the window ran from the first.
        time.Advance(TimeSpan.FromSeconds(21));
        await Count(counters);
        Assert.Equal(11, ((FailingRedis)(object)failing).Calls);
    }

    private static async Task Count(RedisRateLimitCounters counters) =>
        Assert.True(await counters.TryTakeAsync("bucket", 1, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
}
