namespace Bitwarden.Server.Sdk.Resources.Caching;

/// <summary>
/// The feature flags that switch a service cache off, at three levels: every service, one service, one resource.
/// </summary>
/// <remarks>
/// <para>
/// Each flag is a boolean that is <see langword="false"/> unless set, so a flag nobody created, or a flag service that
/// can't be reached, leaves caching and the write guard on. Any level set to <see langword="true"/> applies.
/// </para>
/// <list type="table">
///   <listheader>
///     <term>Flag</term>
///     <description>Switches off</description>
///   </listheader>
///   <item>
///     <term><c>disable-service-cache</c></term>
///     <description>Caching, for every service.</description>
///   </item>
///   <item>
///     <term><c>disable-service-cache.{service}</c></term>
///     <description>Caching, for one service's resources.</description>
///   </item>
///   <item>
///     <term><c>disable-service-cache.{service}.{type}</c></term>
///     <description>Caching, for one resource.</description>
///   </item>
///   <item>
///     <term><c>disable-service-cache-write-guard</c></term>
///     <description>
///     The refusal of a change the cache can't be told of, and caching, for every service.
///     </description>
///   </item>
///   <item>
///     <term><c>disable-service-cache-write-guard.{service}</c></term>
///     <description>
///     The same, for one service's resources.
///     </description>
///   </item>
///   <item>
///     <term><c>disable-service-cache-write-guard.{service}.{type}</c></term>
///     <description>
///     The same, for one resource.
///     </description>
///   </item>
/// </list>
/// <para>
/// The levels are separated by <c>.</c>, which no service or resource name may contain, so no two flags name the same thing:
/// a service and resource whose names join with <c>-</c> into another's could otherwise share one flag.
/// </para>
/// </remarks>
public static class ServiceCacheFlags
{
    /// <summary>
    /// Switches caching off for every service.
    /// </summary>
    public const string Off = "disable-service-cache";

    /// <summary>
    /// Switches the write guard, and caching, off for every service.
    /// </summary>
    public const string WriteGuardOff = "disable-service-cache-write-guard";

    /// <summary>
    /// The flags that switch caching off for a resource, from every service down to the resource.
    /// </summary>
    /// <param name="service">The owner's name.</param>
    /// <param name="resource">The resource type.</param>
    /// <returns>The flag for every service, for the service, and for the resource.</returns>
    /// <exception cref="ArgumentException">A name is empty or contains <c>:</c>, <c>{</c>, <c>}</c> or <c>.</c>.</exception>
    public static IReadOnlyList<string> OffFor(string service, string resource) => Levels(Off, service, resource);

    /// <summary>
    /// The flags that switch the write guard off for a resource, from every service down to the resource.
    /// </summary>
    /// <param name="service">The owner's name.</param>
    /// <param name="resource">The resource type.</param>
    /// <returns>The flag for every service, for the service, and for the resource.</returns>
    /// <exception cref="ArgumentException">A name is empty or contains <c>:</c>, <c>{</c>, <c>}</c> or <c>.</c>.</exception>
    public static IReadOnlyList<string> WriteGuardOffFor(string service, string resource) =>
        Levels(WriteGuardOff, service, resource);

    private static string[] Levels(string flag, string service, string resource)
    {
        OwnedCacheEntry.ThrowIfNotAName(service);
        OwnedCacheEntry.ThrowIfNotAName(resource);

        return [flag, $"{flag}.{service}", $"{flag}.{service}.{resource}"];
    }
}
