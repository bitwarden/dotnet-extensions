namespace Bitwarden.Server.Sdk.Resources.Caching;

/// <summary>
/// An owning service's cache in the <see cref="InProcessServiceCache"/> its process shares, in place of Redis.
/// </summary>
internal sealed class InProcessOwnedCacheStore(InProcessServiceCache cache) : IOwnedCacheStore
{
    public bool Enabled => true;

    public Task<IReadOnlyDictionary<string, string>?> ReadAsync(string key) => Task.FromResult(cache.Read(key));

    public Task<bool> FillAsync(string key, long version, string? owner, string? data, TimeSpan lifetime) =>
        Task.FromResult(cache.Fill(key, version, owner, data, lifetime));

    public Task InvalidateAsync(IReadOnlyCollection<Invalidation> invalidations, TimeSpan lifetime, TimeSpan arrivalLifetime)
    {
        foreach (var invalidation in invalidations)
        {
            cache.Invalidate(invalidation.Key, invalidation.Dead, invalidation.Arrival ? arrivalLifetime : lifetime);
        }

        return Task.CompletedTask;
    }
}
