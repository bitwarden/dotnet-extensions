namespace Bitwarden.Server.Sdk.Resources.Caching.Tests;

/// <summary>
/// Switches with resources off by type, as an incident's feature flags would set them.
/// </summary>
/// <param name="uncached">The resource types not cached.</param>
/// <param name="unguarded">The resource types whose write guard is off.</param>
internal sealed class TestSwitches(string[]? uncached = null, string[]? unguarded = null) : IServiceCacheSwitches
{
    public bool Caches(string service, string resource) =>
        service == ShelfHost.ServiceName && !(uncached ?? []).Contains(resource, StringComparer.Ordinal);

    public bool GuardsWrites(string service, string resource) =>
        service == ShelfHost.ServiceName && !(unguarded ?? []).Contains(resource, StringComparer.Ordinal);
}
