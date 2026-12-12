using System.Net;
using System.Reflection;
using Bitwarden.Server.Sdk.Context;
using Bitwarden.Server.Sdk.CryptoPrimitives;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using static Bitwarden.Server.Sdk.RateLimiting.Tests.IpRateLimitingTests;

namespace Bitwarden.Server.Sdk.RateLimiting.Tests;

/// <summary>
/// Counts kept in Redis (<c>globalSettings:distributedIpRateLimiting</c>): every instance of a service counts an
/// address against one allowance, under the service's own keys, holding no address; while Redis is away, limiting is
/// skipped, and no request is refused for Redis's sake.
/// </summary>
public sealed class RedisRateLimitCountersTests(RateLimitRedisFixture redis) : IClassFixture<RateLimitRedisFixture>
{
    private static readonly CacheSecret Secret = new(Enumerable.Repeat((byte)1, CacheSecret.Length).ToArray());

    [Fact]
    public async Task TwoInstances_ShareOneAllowance()
    {
        var service = $"svc-{Guid.NewGuid():N}";
        using var first = Counters(service);
        using var second = Counters(service);
        var firstInstance = Limits(Options(Rule("post:*", "1m", 2)), counters: first);
        var secondInstance = Limits(Options(Rule("post:*", "1m", 2)), counters: second);

        Assert.Equal(200, await Send(firstInstance, "POST", "/a"));
        Assert.Equal(200, await Send(secondInstance, "POST", "/a"));
        Assert.Equal(429, await Send(firstInstance, "POST", "/a"));
        Assert.Equal(429, await Send(secondInstance, "POST", "/a"));

        Assert.Equal(200, await Send(secondInstance, "POST", "/a", IPAddress.Parse("198.51.100.77")));
    }

    [Fact]
    public async Task AWindow_ClosesAfterItsPeriod()
    {
        using var counters = Counters($"svc-{Guid.NewGuid():N}");

        Assert.True(await counters.TryTakeAsync("bucket", 1, TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
        Assert.False(await counters.TryTakeAsync("bucket", 1, TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));

        await Task.Delay(TimeSpan.FromMilliseconds(1300), TestContext.Current.CancellationToken);

        Assert.True(await counters.TryTakeAsync("bucket", 1, TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
    }

    // Two services carrying a rule for the same route (a proxy in front of Identity, and Identity) each
    // count a request once, not each other's too.
    [Fact]
    public async Task TwoServices_CountApart()
    {
        using var proxy = Counters($"proxy-{Guid.NewGuid():N}");
        using var identity = Counters($"identity-{Guid.NewGuid():N}");

        Assert.True(await proxy.TryTakeAsync("bucket", 1, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
        Assert.True(await identity.TryTakeAsync("bucket", 1, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
    }

    // A key is derived with the rate-limit secret: someone who can read the Redis but holds no secret can't confirm an
    // address by hashing a guess, and two secrets key one bucket apart.
    [Fact]
    public async Task AKey_IsDerivedWithTheSecret()
    {
        var service = $"svc-{Guid.NewGuid():N}";
        var other = new CacheSecret(Enumerable.Repeat((byte)2, CacheSecret.Length).ToArray());
        using var counters = Counters(service);
        using var otherCounters = Counters(service, other);

        Assert.True(await counters.TryTakeAsync("bucket", 1, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
        Assert.True(await otherCounters.TryTakeAsync("bucket", 1, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));

        await using var connection = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);
        var server = connection.GetServer(connection.GetEndPoints()[0]);
        var keys = server.Keys(pattern: $"{service}:*").Select(key => key.ToString()).Order().ToList();

        Assert.Equal(
            new[] { Expected(Secret), Expected(other) }.Order(),
            keys);

        string Expected(CacheSecret secret) =>
            $"{service}:ip-rate-limit:{Convert.ToHexStringLower(CacheKey.DeriveCacheKey(secret, "ip-rate-limit", "bucket").AsSpan())}";
    }

    [Fact]
    public async Task AHost_DerivesKeysWithTheConfiguredSecret()
    {
        var service = $"svc-{Guid.NewGuid():N}";
        var configured = new CacheSecret(Enumerable.Repeat((byte)3, CacheSecret.Length).ToArray());
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["globalSettings:distributedIpRateLimiting:redisConnectionString"] = redis.ConnectionString,
                [RateLimitSecret.SecretKey] = Convert.ToBase64String(Enumerable.Repeat((byte)3, CacheSecret.Length).ToArray()),
            })
            .Build();
        await using var provider = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton<IHostEnvironment>(new ProductionHost(service))
            .AddLogging()
            .AddIpRateLimiting()
            .BuildServiceProvider();

        var counters = provider.GetRequiredService<IRateLimitCounters>();
        Assert.True(await counters.TryTakeAsync("bucket", 1, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));

        await using var connection = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);
        var server = connection.GetServer(connection.GetEndPoints()[0]);
        var key = Assert.Single(server.Keys(pattern: $"{service}:*"));

        Assert.Equal(
            $"{service}:ip-rate-limit:{Convert.ToHexStringLower(CacheKey.DeriveCacheKey(configured, "ip-rate-limit", "bucket").AsSpan())}",
            key.ToString());
    }

    // A service's own name prefixes its keys when it has one, not the host's application name.
    [Fact]
    public async Task AHost_PrefixesKeysWithItsServiceIdentity()
    {
        var service = $"svc-{Guid.NewGuid():N}";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["globalSettings:distributedIpRateLimiting:redisConnectionString"] = redis.ConnectionString,
                [RateLimitSecret.SecretKey] = Convert.ToBase64String(Enumerable.Repeat((byte)3, CacheSecret.Length).ToArray()),
            })
            .Build();
        await using var provider = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton<IHostEnvironment>(new ProductionHost($"host-{Guid.NewGuid():N}"))
            .AddSingleton<IServiceIdentity>(new Identity(service))
            .AddLogging()
            .AddIpRateLimiting()
            .BuildServiceProvider();

        var counters = provider.GetRequiredService<IRateLimitCounters>();
        Assert.True(await counters.TryTakeAsync("bucket", 1, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));

        await using var connection = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);
        var server = connection.GetServer(connection.GetEndPoints()[0]);
        var key = Assert.Single(server.Keys(pattern: $"{service}:*"));
        Assert.StartsWith($"{service}:ip-rate-limit:", key.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Redis_HoldsNoAddress_AndEveryKeyExpires()
    {
        var service = $"svc-{Guid.NewGuid():N}";
        using var counters = Counters(service);
        var limits = Limits(Options(Rule("post:*", "1h", 5)), counters: counters);

        Assert.Equal(200, await Send(limits, "POST", "/a", IPAddress.Parse("192.0.2.200")));

        await using var connection = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);
        var server = connection.GetServer(connection.GetEndPoints()[0]);
        var keys = server.Keys(pattern: $"{service}:*").ToList();

        var key = Assert.Single(keys);
        Assert.DoesNotContain("192.0.2.200", key.ToString(), StringComparison.Ordinal);
        Assert.Matches($"^{service}:ip-rate-limit:[0-9a-f]{{64}}$", key.ToString());
        var ttl = await connection.GetDatabase().KeyTimeToLiveAsync(key);
        Assert.NotNull(ttl);
        Assert.InRange(ttl.Value, TimeSpan.FromMinutes(59), TimeSpan.FromHours(1));
    }

    // A key that lost its expiry gets the window's again with the next count, so no window is left open for good.
    [Fact]
    public async Task AKeyWithoutAnExpiry_GetsOneWithTheNextCount()
    {
        var service = $"svc-{Guid.NewGuid():N}";
        using var counters = Counters(service);
        Assert.True(await counters.TryTakeAsync("bucket", 5, TimeSpan.FromHours(1), TestContext.Current.CancellationToken));
        await using var connection = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);
        var key = Assert.Single(connection.GetServer(connection.GetEndPoints()[0]).Keys(pattern: $"{service}:*"));
        Assert.True(await connection.GetDatabase().KeyPersistAsync(key));

        Assert.True(await counters.TryTakeAsync("bucket", 5, TimeSpan.FromHours(1), TestContext.Current.CancellationToken));

        var ttl = await connection.GetDatabase().KeyTimeToLiveAsync(key);
        Assert.NotNull(ttl);
        Assert.InRange(ttl.Value, TimeSpan.FromMinutes(59), TimeSpan.FromHours(1));
    }

    // A connection that failed for good would be kept, and shared limits would stay off until the host restarts.
    [Fact]
    public async Task Connect_DoesNotFailWhenRedisIsAway()
    {
        await using var connection = await RedisRateLimitCounters.Connect("127.0.0.1:1,connectTimeout=200")();

        Assert.False(connection.IsConnected);
    }

    [Fact]
    public async Task RedisAway_SkipsLimiting()
    {
        using var counters = new RedisRateLimitCounters(
            RedisRateLimitCounters.Connect("127.0.0.1:1,connectTimeout=200"),
            "svc",
            Secret,
            new DistributedIpRateLimitingOptions(),
            TimeProvider.System,
            NullLogger<RedisRateLimitCounters>.Instance);
        var limits = Limits(Options(Rule("post:*", "1m", 1)), counters: counters);

        Assert.Equal(200, await Send(limits, "POST", "/a"));
        Assert.Equal(200, await Send(limits, "POST", "/a"));
    }

    // The threshold: enough failures within the window, here 3 within 120 seconds, set Redis aside until the window
    // closes. RedisRateLimitCountersThresholdTests pins the defaults.
    [Fact]
    public async Task EnoughFailures_SetRedisAside_UntilTheWindowCloses()
    {
        var time = new ManualTime();
        var failing = FailingRedis.Create();
        using var counters = new RedisRateLimitCounters(
            () => Task.FromResult<IConnectionMultiplexer>(failing),
            "svc",
            Secret,
            new DistributedIpRateLimitingOptions { MaxRedisTimeoutsThreshold = 3, SlidingWindowSeconds = 120 },
            time,
            NullLogger<RedisRateLimitCounters>.Instance);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.True(await counters.TryTakeAsync("bucket", 1, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
        }

        Assert.Equal(3, ((FailingRedis)(object)failing).Calls);

        time.Advance(TimeSpan.FromSeconds(121));
        Assert.True(await counters.TryTakeAsync("bucket", 1, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
        Assert.Equal(4, ((FailingRedis)(object)failing).Calls);
    }

    // A Redis that fails other than by timing out (a connection lost mid-command) lets the request through too, and
    // counts towards setting Redis aside.
    [Fact]
    public async Task ARedisFailure_LetsTheRequestThrough_AndCountsTowardsSettingRedisAside()
    {
        var failing = FailingRedis.Create(failure: () => new RedisConnectionException(ConnectionFailureType.SocketClosed, "Closed"));
        using var counters = new RedisRateLimitCounters(
            () => Task.FromResult(failing),
            "svc",
            Secret,
            new DistributedIpRateLimitingOptions { MaxRedisTimeoutsThreshold = 2, SlidingWindowSeconds = 120 },
            TimeProvider.System,
            NullLogger<RedisRateLimitCounters>.Instance);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.True(await counters.TryTakeAsync("bucket", 1, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
        }

        Assert.Equal(2, ((FailingRedis)(object)failing).Calls);
    }

    // A limit below one still lets a window's first request through, as the in-memory counts do.
    [Fact]
    public async Task ALimitBelowOne_AllowsTheWindowsFirstRequest()
    {
        using var counters = Counters($"svc-{Guid.NewGuid():N}");

        Assert.True(await counters.TryTakeAsync("bucket", 0, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
        Assert.False(await counters.TryTakeAsync("bucket", 0, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Connect_AConnectionStringThatDoesNotParse_Throws() =>
        Assert.ThrowsAny<ArgumentException>(() => RedisRateLimitCounters.Connect("localhost,notAnOption=1"));

    // Connecting waits for the first count: a service starts, and is disposed, without reaching Redis.
    [Fact]
    public void Dispose_BeforeAnyCount_NeverConnects()
    {
        var connects = 0;
        var counters = new RedisRateLimitCounters(
            () =>
            {
                connects++;
                return Task.FromResult(FailingRedis.Create());
            },
            "svc",
            Secret,
            new DistributedIpRateLimitingOptions(),
            TimeProvider.System,
            NullLogger<RedisRateLimitCounters>.Instance);

        counters.Dispose();

        Assert.Equal(0, connects);
    }

    [Fact]
    public async Task Disconnected_SendsNothing_AndLetsEveryRequestThrough()
    {
        var disconnected = FailingRedis.Create(connected: false);
        using var counters = new RedisRateLimitCounters(
            () => Task.FromResult(disconnected),
            "svc",
            Secret,
            new DistributedIpRateLimitingOptions(),
            TimeProvider.System,
            NullLogger<RedisRateLimitCounters>.Instance);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.True(await counters.TryTakeAsync("bucket", 1, TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
        }

        Assert.Equal(0, ((FailingRedis)(object)disconnected).Calls);
    }

    private RedisRateLimitCounters Counters(string service, CacheSecret? secret = null) => new(
        RedisRateLimitCounters.Connect(redis.ConnectionString),
        service,
        secret ?? Secret,
        new DistributedIpRateLimitingOptions(),
        TimeProvider.System,
        NullLogger<RedisRateLimitCounters>.Instance);

    private static IpRateLimitOptions Options(params IpRateLimitRule[] rules) => new() { GeneralRules = [.. rules] };

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }

    /// <summary>
    /// A Redis whose every script fails (times out unless asked otherwise), connected unless asked otherwise.
    /// </summary>
    public class FailingRedis : DispatchProxy
    {
        public int Calls;

        public Func<Exception> Failure = () => new RedisTimeoutException("Timeout", CommandStatus.Sent);

        private bool _connected = true;

        public static IConnectionMultiplexer Create(bool connected = true, Func<Exception>? failure = null)
        {
            var multiplexer = DispatchProxy.Create<IConnectionMultiplexer, FailingRedis>();
            ((FailingRedis)(object)multiplexer)._connected = connected;
            if (failure is not null)
            {
                ((FailingRedis)(object)multiplexer).Failure = failure;
            }

            return multiplexer;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case "get_IsConnected":
                    return _connected;
                case "GetDatabase":
                    var database = DispatchProxy.Create<IDatabase, FailingDatabase>();
                    ((FailingDatabase)(object)database).Owner = this;
                    return database;
                case "Dispose":
                    return null;
                default:
                    throw new NotSupportedException(targetMethod?.Name);
            }
        }
    }

    private sealed class Identity(string name) : IServiceIdentity
    {
        public string Name => name;
        public string Title => name;
        public bool IsProductService => false;
        public string Audience => name;
    }

    private sealed class ProductionHost(string applicationName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = applicationName;
        public string ContentRootPath { get; set; } = "/";
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    public class FailingDatabase : DispatchProxy
    {
        public FailingRedis Owner = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "ScriptEvaluateAsync")
            {
                Interlocked.Increment(ref Owner.Calls);
                return Task.FromException<RedisResult>(Owner.Failure());
            }

            throw new NotSupportedException(targetMethod?.Name);
        }
    }
}
