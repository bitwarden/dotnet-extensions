namespace Bitwarden.Server.Sdk.Resources.Caching;

/// <summary>
/// What a service caching in process must not also have: the service cache's Redis.
/// </summary>
internal sealed class InProcessServiceCacheCheck
{
    /// <summary>
    /// <c>Caching:Owned:Redis:Configuration</c>, which must be unset.
    /// </summary>
    public string? Redis { get; set; }
}
