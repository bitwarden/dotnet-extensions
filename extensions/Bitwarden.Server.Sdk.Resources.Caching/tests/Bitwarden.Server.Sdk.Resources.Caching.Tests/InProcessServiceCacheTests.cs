using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StackExchange.Redis;

namespace Bitwarden.Server.Sdk.Resources.Caching.Tests;

/// <summary>
/// The services of one process share one service cache in memory, which keeps entries and tombstones exactly as the
/// Redis scripts keep them.
/// </summary>
public sealed class InProcessServiceCacheTests(RedisFixture redis) : IClassFixture<RedisFixture>, IAsyncLifetime
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private static readonly Guid Ours = Guid.NewGuid();

    // Each step: a fill (version, owner, data; null data for "nothing recorded") or an invalidation (dead version).
    private static readonly Dictionary<string, Step[]> Sequences = new(StringComparer.Ordinal)
    {
        ["fill-empty"] = [Fill(1, "{}")],
        ["fill-older-over-entry"] = [Fill(5, "{\"a\":5}"), Fill(4, "{\"a\":4}")],
        ["fill-newer-over-entry"] = [Fill(4, "{\"a\":4}"), Fill(5, "{\"a\":5}")],
        ["fill-same-exactly"] = [Fill(5, "{\"a\":5}"), Fill(5, "{\"a\":5}")],
        ["fill-same-different-data"] = [Fill(5, "{\"a\":5}"), Fill(5, "{\"b\":5}")],
        ["fill-same-different-owner"] = [Fill(5, "{}", "{\"o\":1}"), Fill(5, "{}", "{\"o\":2}")],
        ["fill-same-owner-then-none"] = [Fill(5, "{}", "{\"o\":1}"), Fill(5, "{}")],
        ["fill-same-nothing-recorded"] = [Fill(5, null), Fill(5, null)],
        ["fill-same-nothing-then-data"] = [Fill(5, null), Fill(5, "{}")],
        ["fill-empty-data"] = [Fill(5, string.Empty), Fill(5, string.Empty)],
        ["fill-empty-owner"] = [Fill(5, "{}", string.Empty), Fill(5, "{}")],
        ["fill-over-tombstone-of-its-version"] = [Invalidate(5), Fill(5, "{}")],
        ["fill-over-tombstone-of-older"] = [Invalidate(5), Fill(6, "{}")],
        ["fill-over-tombstone-of-newer"] = [Invalidate(6), Fill(5, "{}")],
        ["fill-over-every-version"] = [Invalidate(Invalidation.EveryVersion), Fill(7, "{}")],
        ["invalidate-empty"] = [Invalidate(5)],
        ["invalidate-older-entry"] = [Fill(4, "{}"), Invalidate(5)],
        ["invalidate-entry-of-its-version"] = [Fill(5, "{}"), Invalidate(5)],
        ["invalidate-newer-entry"] = [Fill(6, "{}"), Invalidate(5)],
        ["invalidate-tombstone-of-newer"] = [Invalidate(6), Invalidate(5)],
        ["invalidate-tombstone-of-same"] = [Invalidate(5), Invalidate(5)],
        ["invalidate-tombstone-of-older"] = [Invalidate(4), Invalidate(5)],
        ["refill-after-newer-tombstone"] = [Fill(4, "{}"), Invalidate(4), Fill(5, "{\"a\":5}"), Fill(4, "{}")],
    };

    private ConnectionMultiplexer _redis = null!;
    private OwnedCacheConnection _connection = null!;

    public static TheoryData<string> SequenceNames => [.. Sequences.Keys];

    public async ValueTask InitializeAsync()
    {
        _redis = await ConnectionMultiplexer.ConnectAsync(redis.Hostname);
        _connection = new OwnedCacheConnection(redis.Hostname);
    }

    public async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync();
        await _redis.DisposeAsync();
    }

    // The same steps against Redis's scripts and the cache in memory: each fill answers alike, and the key ends alike.
    [Theory]
    [MemberData(nameof(SequenceNames))]
    public async Task Steps_AsRedisTakesThem(string sequence)
    {
        var key = $"shelf-service:book:{Guid.NewGuid()}";
        var redisStore = new RedisOwnedCacheStore(_connection, NullLogger<RedisOwnedCacheStore>.Instance);
        var memory = new InProcessOwnedCacheStore(new InProcessServiceCache());

        foreach (var step in Sequences[sequence])
        {
            if (step.Dead is { } dead)
            {
                await redisStore.InvalidateAsync([new Invalidation(key, dead)], Lifetime, Lifetime);
                await memory.InvalidateAsync([new Invalidation(key, dead)], Lifetime, Lifetime);
            }
            else
            {
                Assert.Equal(
                    await redisStore.FillAsync(key, step.Version, step.Owner, step.Data, Lifetime),
                    await memory.FillAsync(key, step.Version, step.Owner, step.Data, Lifetime));
            }
        }

        var held = (await _redis.GetDatabase().HashGetAllAsync(key))
            .ToDictionary(field => field.Name.ToString(), field => field.Value.ToString(), StringComparer.Ordinal);
        Assert.Equal(
            held.OrderBy(field => field.Key, StringComparer.Ordinal),
            (await memory.ReadAsync(key) ?? new Dictionary<string, string>()).OrderBy(field => field.Key, StringComparer.Ordinal));
    }

    [Fact]
    public void Read_AfterItsLifetime_Nothing()
    {
        var time = new FakeTimeProvider();
        var cache = new InProcessServiceCache(time);
        cache.Fill("k", 1, null, "{}", TimeSpan.FromMinutes(1));

        time.Advance(TimeSpan.FromSeconds(59));
        Assert.NotNull(cache.Read("k"));

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(cache.Read("k"));
    }

    // A key nobody reads again is dropped by the next write a minute or more after the last sweep, so memory follows
    // the lifetimes.
    [Fact]
    public void Fill_AMinuteAfterTheLastSweep_DropsExpiredKeys()
    {
        var time = new FakeTimeProvider();
        var cache = new InProcessServiceCache(time);
        cache.Fill("expired", 1, null, "{}", TimeSpan.FromSeconds(30));
        cache.Fill("live", 1, null, "{}", TimeSpan.FromMinutes(5));

        time.Advance(TimeSpan.FromSeconds(59));
        cache.Fill("other", 1, null, "{}", TimeSpan.FromMinutes(5));
        Assert.Equal(3, cache.Count);

        time.Advance(TimeSpan.FromSeconds(1));
        cache.Fill("another", 1, null, "{}", TimeSpan.FromMinutes(5));
        Assert.Equal(3, cache.Count);
        Assert.NotNull(cache.Read("live"));
    }

    // Once its tombstone has gone, a key takes any version again, as Redis does once the tombstone's key expires.
    [Fact]
    public void Fill_AfterTheTombstoneExpires_Written()
    {
        var time = new FakeTimeProvider();
        var cache = new InProcessServiceCache(time);
        cache.Invalidate("k", 5, TimeSpan.FromMinutes(1));
        Assert.False(cache.Fill("k", 5, null, "{}", Lifetime));

        time.Advance(TimeSpan.FromMinutes(1));

        Assert.True(cache.Fill("k", 5, null, "{}", Lifetime));
    }

    // A tombstone renewed with a shorter lifetime keeps the longer: it still has fills to refuse.
    [Fact]
    public void Invalidate_RenewedShorter_KeepsItsLifetime()
    {
        var time = new FakeTimeProvider();
        var cache = new InProcessServiceCache(time);
        cache.Invalidate("k", 5, TimeSpan.FromMinutes(10));

        cache.Invalidate("k", 5, TimeSpan.FromMinutes(1));
        time.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal("1", cache.Read("k")![OwnedCacheEntry.Gone]);
        time.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(cache.Read("k"));
    }

    // An arrival's short tombstone replacing a deletion's keeps the deletion's remaining life.
    [Fact]
    public void Invalidate_ReplacedShorter_KeepsTheLongerLifetime()
    {
        var time = new FakeTimeProvider();
        var cache = new InProcessServiceCache(time);
        cache.Invalidate("k", 5, TimeSpan.FromMinutes(10));

        cache.Invalidate("k", 6, TimeSpan.FromMinutes(1));
        time.Advance(TimeSpan.FromMinutes(5));

        var held = cache.Read("k")!;
        Assert.Equal("6", held[OwnedCacheEntry.Version]);
        Assert.Equal("1", held[OwnedCacheEntry.Gone]);
    }

    // A renewed tombstone lives on from its renewal, as PEXPIRE sets it.
    [Fact]
    public void Invalidate_RenewedLonger_LivesTheNewLifetime()
    {
        var time = new FakeTimeProvider();
        var cache = new InProcessServiceCache(time);
        cache.Invalidate("k", 5, TimeSpan.FromMinutes(1));

        time.Advance(TimeSpan.FromSeconds(30));
        cache.Invalidate("k", 5, TimeSpan.FromMinutes(10));
        time.Advance(TimeSpan.FromMinutes(5));

        Assert.NotNull(cache.Read("k"));
    }

    // What a reader is given is a copy: changing it changes nothing held.
    [Fact]
    public void Read_ACopy()
    {
        var cache = new InProcessServiceCache();
        cache.Fill("k", 1, null, "{}", Lifetime);

        var first = (Dictionary<string, string>)cache.Read("k")!;
        first[OwnedCacheEntry.Data] = "changed";

        Assert.Equal("{}", cache.Read("k")![OwnedCacheEntry.Data]);
    }

    // The owning service fills the shared cache on a read and tombstones it on a change, with no Redis.
    [Fact]
    public async Task Service_FillsAndInvalidatesTheSharedCache()
    {
        var cache = new InProcessServiceCache();
        var book = Guid.NewGuid();
        var key = $"{ShelfHost.ServiceName}:book:{book}";
        await using var host = await StartAsync(cache, book);

        Assert.IsType<InProcessOwnedCacheStore>(host.Services.GetRequiredService<IOwnedCacheStore>());
        using (var response = await host.GetAsync($"/api/v1/books/{book}", Ours))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal("3", cache.Read(key)![OwnedCacheEntry.Version]);
        Assert.False(cache.Read(key)!.ContainsKey(OwnedCacheEntry.Gone));

        await host.InScopeAsync(Ours, async database =>
        {
            (await database.Books.SingleAsync(row => row.Id == book, TestContext.Current.CancellationToken)).Title = "Dune Messiah";
            await database.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

        Assert.Equal("1", cache.Read(key)![OwnedCacheEntry.Gone]);
    }

    // An entry written to one and read from the other would never be invalidated where it is read.
    [Fact]
    public async Task Service_RedisConfiguredAsWell_RefusesToStart()
    {
        var refusal = await Assert.ThrowsAsync<OptionsValidationException>(() => ShelfHost.StartAsync(
            redis.Service,
            services => services.AddInProcessServiceCache(new InProcessServiceCache())));

        Assert.Equal(
            $"The service caches in process, and '{OwnedCacheEntry.ConnectionKey}' is set as well. Remove that setting "
            + "from the service's settings.",
            Assert.Single(refusal.Failures));
    }

    private static Step Fill(long version, string? data, string? owner = null) => new(version, owner, data, null);

    private static Step Invalidate(long dead) => new(0, null, null, dead);

    private static async Task<ShelfHost> StartAsync(InProcessServiceCache cache, Guid book)
    {
        var host = await ShelfHost.StartAsync(null, services => services
            .AddQuery<IGetBookQuery, GetBookQuery>()
            .AddOwnedCache<ShelfContext>()
            .AddInProcessServiceCache(cache));

        await host.InScopeAsync(Ours, async database =>
        {
            database.Books.Add(new BookEntity { Id = book, OrganizationId = Ours, Title = "Dune", Version = 3 });
            await database.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

        return host;
    }

    private sealed record Step(long Version, string? Owner, string? Data, long? Dead);
}
