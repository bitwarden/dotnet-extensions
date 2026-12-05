namespace Bitwarden.Server.Sdk.Resources.Caching;

/// <summary>
/// The switches a host has when it registers none of its own.
/// </summary>
public static class ServiceCacheSwitches
{
    /// <summary>
    /// Every resource cached, and every write guarded as declared.
    /// </summary>
    public static IServiceCacheSwitches AlwaysOn { get; } = new On();

    private sealed class On : IServiceCacheSwitches
    {
        public bool Caches(string service, string resource) => true;

        public bool GuardsWrites(string service, string resource) => true;
    }
}
