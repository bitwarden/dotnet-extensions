namespace Bitwarden.Server.Sdk.Resources.Caching;

/// <summary>
/// Switches a service cache's resources off while the services run: for an incident, without a release.
/// </summary>
/// <remarks>
/// <para>
/// Asked by the owner and by every client reading its cache, with the owner's name and the resource type, so both
/// sides follow one switch. The owner asks before it reads or fills an entry, and when the cache can't be told of a
/// change; a client asks before it reads one. Neither side ever skips invalidating: a change made while a resource is
/// switched off still tombstones its entries when Redis is reachable.
/// </para>
/// <para>
/// A host hosting the platform registers switches backed by feature flags (<see cref="ServiceCacheFlags"/>). Without
/// one, every resource is on (<see cref="ServiceCacheSwitches.AlwaysOn"/>).
/// </para>
/// <para>
/// The switches add to a resource's configured setting (<see cref="OwnedCacheEntry.ResourcesSection"/>), never replace
/// it: a resource is cached only when its setting is on and <see cref="Caches"/> answers <see langword="true"/>.
/// </para>
/// </remarks>
public interface IServiceCacheSwitches
{
    /// <summary>
    /// Whether the resource is read from and filled into the cache. When not, the owner answers from its database and
    /// fills nothing, and a client asks the owner.
    /// </summary>
    /// <param name="service">The owner's name: the cache's prefix.</param>
    /// <param name="resource">The resource type.</param>
    /// <returns><see langword="true"/> unless the resource is switched off.</returns>
    bool Caches(string service, string resource);

    /// <summary>
    /// Whether a change the cache can't be told of is refused (<c>503</c>) where the resource declares it so. When not,
    /// the change commits with a warning and the entries it made stale stay in Redis until they expire.
    /// </summary>
    /// <param name="service">The owner's name: the cache's prefix.</param>
    /// <param name="resource">The resource type.</param>
    /// <returns><see langword="true"/> unless the write guard is switched off for the resource.</returns>
    /// <remarks>
    /// An emergency switch, for when Redis is unreachable and refusing every change would stop people saving anything.
    /// While it is off the resource isn't cached either (<see cref="Caches"/> answers <see langword="false"/>), so
    /// nobody reads what a change couldn't invalidate. Entries left stale outlive the switch: keep caching off for the
    /// resource's lifetime after Redis is back before switching the guard on again.
    /// </remarks>
    bool GuardsWrites(string service, string resource);
}
