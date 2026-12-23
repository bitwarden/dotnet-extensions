using Bitwarden.Server.Sdk.Idempotency;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Registers idempotency keys' options and store.
/// </summary>
public static class IdempotencyServiceCollectionExtensions
{
    /// <summary>
    /// Adds idempotency keys: a write another service sends with an <c>Idempotency-Key</c> is done at most once, and
    /// its first answer replayed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Records are kept in Redis (<c>Idempotency:Redis:Configuration</c>) when it is set and the service's data
    /// protection key ring is persisted, so every instance sees them; otherwise in this process. Settings are read from
    /// <c>Idempotency:*</c>. Outside <c>Development</c>, a host whose <c>Idempotency:Redis:Configuration</c> names no
    /// Redis user of the service's own, or that sets it without <c>Idempotency:RecordSecret</c> or a persisted data
    /// protection key ring, refuses to start.
    /// </para>
    /// <para>
    /// The middleware is added with <see cref="IdempotencyApplicationBuilderExtensions.UseIdempotencyKeys"/>.
    /// </para>
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The service's configuration.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddIdempotencyKeys(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<IdempotencyOptions>().Bind(configuration.GetSection(IdempotencyOptions.Section));

        services.TryAddSingleton(provider =>
        {
            var configured = provider.GetRequiredService<IConfiguration>();
            return new RecordSecret(RecordSecret.Read(
                configured[IdempotencyOptions.RecordSecretKey],
                configured[IdempotencyOptions.RedisConfigurationKey],
                provider.GetRequiredService<IHostEnvironment>().EnvironmentName));
        });

        // Made as the host starts, so a setting it refuses stops the host, not the first keyed write.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, IdempotencyStartupCheck>(provider =>
        {
            var connection = provider.GetRequiredService<IConfiguration>()[IdempotencyOptions.RedisConfigurationKey];
            var environmentName = provider.GetRequiredService<IHostEnvironment>().EnvironmentName;

            RedisUserCheck.Require(connection, IdempotencyOptions.RedisConfigurationKey, environmentName);
            provider.GetRequiredService<RecordSecret>();
            SharedKeyRingCheck.Require(
                connection,
                KeyRingIsPersisted(provider),
                environmentName,
                provider.GetRequiredService<ILogger<IdempotencyStartupCheck>>());
            return new IdempotencyStartupCheck();
        }));

        // Seals what is kept, with the key ring the host configures, if any.
        services.AddDataProtection();

        services.TryAddSingleton<IIdempotencyStore>(provider =>
        {
            var connection = provider.GetRequiredService<IConfiguration>()[IdempotencyOptions.RedisConfigurationKey];

            // Without a persisted key ring, a record kept by one instance would be unopenable at the next, so it stays
            // in the process that can open it.
            if (string.IsNullOrWhiteSpace(connection) || !KeyRingIsPersisted(provider))
            {
                return new MemoryIdempotencyStore(provider.GetService<TimeProvider>() ?? TimeProvider.System);
            }

            return new RedisIdempotencyStore(
                RedisIdempotencyStore.Connect(connection),
                provider.GetRequiredService<ILogger<RedisIdempotencyStore>>());
        });

        return services;
    }

    private static bool KeyRingIsPersisted(IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<KeyManagementOptions>>().Value.XmlRepository is not null;

    private sealed class IdempotencyStartupCheck : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
