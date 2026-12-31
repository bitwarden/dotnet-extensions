using Bitwarden.Server.Sdk.Context;
using Bitwarden.Server.Sdk.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Registers per-address request limits (<see cref="IpRateLimitOptions"/>).
/// </summary>
public static class IpRateLimitingServiceCollectionExtensions
{
    /// <summary>
    /// Adds per-address request limits, read from <c>IpRateLimitOptions</c>, counted in this process or, with
    /// <c>globalSettings:distributedIpRateLimiting</c>, in a Redis every instance shares. Off when self-hosted or with
    /// no rules. Counts in Redis are keyed with <see cref="RateLimitSecret"/>, which outside <c>Development</c> must
    /// be set whenever a Redis is configured and enabled, even while limits are off.
    /// </summary>
    /// <remarks>
    /// The counters are Redis when shared counting is enabled and has a connection string, and this process's memory
    /// otherwise. The middleware builds them as the pipeline is built, so a host missing the secret doesn't start.
    /// Self-hosting is read from <c>IBitwardenEnvironment.SelfHosted</c>, which this registers if the host hasn't.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddIpRateLimiting(this IServiceCollection services)
    {
        services.AddBitwardenEnvironment();
        services.AddOptions<IpRateLimitOptions>().BindConfiguration(IpRateLimitOptions.SectionName);
        services.TryAddSingleton<IIpRateLimitRefusal, PlatformIpRateLimitRefusal>();
        services.AddOptions<DistributedIpRateLimitingOptions>().BindConfiguration(DistributedIpRateLimitingOptions.SectionName);
        services.TryAddSingleton(provider => new MemoryRateLimitCounters(provider.GetService<TimeProvider>() ?? TimeProvider.System));
        services.TryAddSingleton<IRateLimitCounters>(provider =>
        {
            var distributed = provider.GetRequiredService<IOptions<DistributedIpRateLimitingOptions>>().Value;

            if (!distributed.Enabled || string.IsNullOrWhiteSpace(distributed.RedisConnectionString))
            {
                return provider.GetRequiredService<MemoryRateLimitCounters>();
            }

            return new RedisRateLimitCounters(
                RedisRateLimitCounters.Connect(distributed.RedisConnectionString),
                provider.GetService<IServiceIdentity>()?.Name ?? provider.GetRequiredService<IHostEnvironment>().ApplicationName,
                RateLimitSecret.ReadSecret(
                    provider.GetRequiredService<IConfiguration>(),
                    provider.GetRequiredService<IHostEnvironment>().EnvironmentName),
                distributed,
                provider.GetService<TimeProvider>() ?? TimeProvider.System,
                provider.GetRequiredService<ILogger<RedisRateLimitCounters>>());
        });
        services.TryAddSingleton<IpRateLimiting>();

        return services;
    }
}
