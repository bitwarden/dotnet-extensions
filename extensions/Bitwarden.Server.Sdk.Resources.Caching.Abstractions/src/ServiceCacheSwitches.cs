namespace Bitwarden.Server.Sdk.Resources.Caching;

/// <summary>
/// The switches a host has when it registers none of its own.
/// </summary>
public static class ServiceCacheSwitches
{
    /// <summary>
    /// No resource switched off, and every write guarded as declared: a resource is then cached as its configured
    /// setting says.
    /// </summary>
    public static IServiceCacheSwitches AlwaysOn { get; } = new On();

    private sealed class On : IServiceCacheSwitches
    {
        public bool Caches(string service, string resource) => true;

        public bool GuardsWrites(string service, string resource) => true;
    }
}
