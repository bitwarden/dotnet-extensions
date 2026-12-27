namespace Bitwarden.Server.Sdk.Resources.Caching.Tests;

internal sealed class TestSwitches(string[]? uncached = null, string[]? unguarded = null) : IServiceCacheSwitches
{
    public bool Caches(string service, string resource) =>
        service == ShelfHost.ServiceName && !(uncached ?? []).Contains(resource, StringComparer.Ordinal);

    public bool GuardsWrites(string service, string resource) =>
        service == ShelfHost.ServiceName && !(unguarded ?? []).Contains(resource, StringComparer.Ordinal);
}
