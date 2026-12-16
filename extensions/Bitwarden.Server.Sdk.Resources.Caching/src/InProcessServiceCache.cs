using System.Globalization;

namespace Bitwarden.Server.Sdk.Resources.Caching;

/// <summary>
/// The service cache of every service in one process, held in memory and shared, in place of Redis: each owning
/// service writes its entries here, and every service's clients read them, so an owner's invalidation reaches every
/// reader. A host creates one and gives it to each service with
/// <see cref="Microsoft.Extensions.DependencyInjection.InProcessServiceCacheServiceCollectionExtensions.AddInProcessServiceCache"/>,
/// and its <see cref="Read"/> to each service's clients.
/// </summary>
/// <remarks>
/// <para>
/// Entries and tombstones behave exactly as the Redis scripts make them (<see cref="RedisOwnedCacheStore"/>): a fill
/// writes only a version newer than a tombstone marks dead, or than the entry it replaces; an invalidation leaves a
/// tombstone unless a newer entry is there, and never shortens one. Nothing is evicted before its lifetime ends, which
/// tombstones depend on.
/// </para>
/// <para>
/// Only an owning service writes, through its owned cache; a client only reads. The process holds it, so a restart
/// empties it, as it does no harm to: every read after a miss is answered by the owning service.
/// </para>
/// </remarks>
public sealed class InProcessServiceCache
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);

    // As Redis holds it: the number's text.
    private static readonly string FormatText = OwnedCacheEntry.CurrentFormat.ToString(CultureInfo.InvariantCulture);

    private readonly Dictionary<string, Held> _entries = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;
    private DateTimeOffset _lastSweep;

    /// <summary>
    /// Creates an empty cache.
    /// </summary>
    /// <param name="time">The clock entries expire by; the system's when null.</param>
    public InProcessServiceCache(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _lastSweep = _time.GetUtcNow();
    }

    /// <summary>
    /// How many keys are held in memory, expired ones not yet dropped included.
    /// </summary>
    internal int Count
    {
        get
        {
            lock (_entries)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// Reads an entry's fields, as a client reads the owner's entry from Redis.
    /// </summary>
    /// <param name="key">The entry's key.</param>
    /// <returns>The fields, or null when there is no entry.</returns>
    public IReadOnlyDictionary<string, string>? Read(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_entries)
        {
            return Current(key) is { } held ? new Dictionary<string, string>(held.Fields, StringComparer.Ordinal) : null;
        }
    }

    /// <summary>
    /// Writes an entry unless a tombstone marks this version dead, a newer entry is there, or a different one is at
    /// this version: the Redis fill script (<see cref="RedisOwnedCacheStore.FillScript"/>).
    /// </summary>
    /// <returns>Whether the entry now holds it: written, or already held exactly.</returns>
    internal bool Fill(string key, long version, string? owner, string? data, TimeSpan lifetime)
    {
        lock (_entries)
        {
            Sweep();
            if (Current(key) is { } held)
            {
                var current = held.Version;
                if (held.Fields.ContainsKey(OwnedCacheEntry.Gone))
                {
                    if (version <= current)
                    {
                        return false;
                    }
                }
                else if (current > version)
                {
                    return false;
                }
                else if (current == version && held.Fields.GetValueOrDefault(OwnedCacheEntry.Format) == FormatText)
                {
                    var same = held.Fields.GetValueOrDefault(OwnedCacheEntry.Owner, string.Empty) == (owner ?? string.Empty)
                        && (data is null
                            ? held.Fields.ContainsKey(OwnedCacheEntry.None)
                            : !held.Fields.ContainsKey(OwnedCacheEntry.None) && held.Fields.GetValueOrDefault(OwnedCacheEntry.Data) == data);
                    return same;
                }
            }

            var fields = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [OwnedCacheEntry.Version] = version.ToString(CultureInfo.InvariantCulture),
                [OwnedCacheEntry.Format] = FormatText,
            };
            if (!string.IsNullOrEmpty(owner))
            {
                fields[OwnedCacheEntry.Owner] = owner;
            }

            if (data is null)
            {
                fields[OwnedCacheEntry.None] = "1";
            }
            else
            {
                fields[OwnedCacheEntry.Data] = data;
            }

            _entries[key] = new Held(fields, version, _time.GetUtcNow() + lifetime);
            return true;
        }
    }

    /// <summary>
    /// Leaves a tombstone marking <paramref name="dead"/> dead, unless one already marks it or a newer version dead, whose
    /// lifetime is renewed, or a newer entry is there: the Redis invalidate script
    /// (<see cref="RedisOwnedCacheStore.InvalidateScript"/>). A tombstone never expires sooner for being renewed or
    /// replaced.
    /// </summary>
    internal void Invalidate(string key, long dead, TimeSpan lifetime)
    {
        lock (_entries)
        {
            Sweep();
            var now = _time.GetUtcNow();
            var expires = now + lifetime;
            if (Current(key) is { } held)
            {
                var tombstone = held.Fields.ContainsKey(OwnedCacheEntry.Gone);
                if (tombstone && held.Expires > expires)
                {
                    expires = held.Expires;
                }

                if (tombstone && held.Version >= dead)
                {
                    _entries[key] = held with { Expires = expires };
                    return;
                }

                if (!tombstone && held.Version > dead)
                {
                    // An entry newer than what this change makes dead: keep it.
                    return;
                }
            }

            _entries[key] = new Held(
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    [OwnedCacheEntry.Version] = dead.ToString(CultureInfo.InvariantCulture),
                    [OwnedCacheEntry.Gone] = "1",
                },
                dead,
                expires);
        }
    }

    // Under the lock: the entry at key, unless it has expired, which it then no longer is.
    private Held? Current(string key)
    {
        if (!_entries.TryGetValue(key, out var held))
        {
            return null;
        }

        if (held.Expires <= _time.GetUtcNow())
        {
            _entries.Remove(key);
            return null;
        }

        return held;
    }

    // Under the lock: drops what has expired, at most once a minute, so memory follows the lifetimes.
    private void Sweep()
    {
        var now = _time.GetUtcNow();
        if (now - _lastSweep < SweepInterval)
        {
            return;
        }

        _lastSweep = now;
        foreach (var key in _entries.Where(entry => entry.Value.Expires <= now).Select(entry => entry.Key).ToList())
        {
            _entries.Remove(key);
        }
    }

    private sealed record Held(Dictionary<string, string> Fields, long Version, DateTimeOffset Expires);
}
