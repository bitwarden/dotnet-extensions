using Bitwarden.Server.Sdk.Resources.Caching;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Extension methods for sharing one service cache among the services of one process, without Redis.
/// </summary>
public static class InProcessServiceCacheServiceCollectionExtensions
{
    /// <summary>
    /// Writes this service's owned cache to, and reads other services' from, <paramref name="cache"/>, which every
    /// service in the process shares, instead of Redis.
    /// </summary>
    /// <remarks>
    /// For a host that runs several services in one process. Configuration can't choose it, and a service that also
    /// configures the service cache's Redis (<c>Caching:Owned:Redis:Configuration</c>) refuses to start: an entry would
    /// be written to one and read from the other. The service's clients read the same cache when the host also passes
    /// its <see cref="InProcessServiceCache.Read"/> to the client package's <c>AddInProcessCacheReads</c>.
    /// </remarks>
    /// <param name="services">The service's service collection.</param>
    /// <param name="cache">The process's service cache.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddInProcessServiceCache(this IServiceCollection services, InProcessServiceCache cache)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(cache);

        services.AddSingleton(cache);
        services.AddOptions<InProcessServiceCacheCheck>()
            .Configure<IConfiguration>((check, configuration) => check.Redis = configuration[OwnedCacheEntry.ConnectionKey])
            .Validate(
                check => string.IsNullOrWhiteSpace(check.Redis),
                $"The service caches in process, and '{OwnedCacheEntry.ConnectionKey}' is set as well. Remove that "
                + "setting from the service's settings.")
            .ValidateOnStart();
        return services;
    }
}
