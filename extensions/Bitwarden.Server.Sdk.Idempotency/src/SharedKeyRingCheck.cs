using Bitwarden.Server.Sdk.Resources.Caching;
using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.Idempotency;

/// <summary>
/// Refuses, as the host starts, an idempotency Redis connection without a persisted data protection key ring, outside
/// <c>Development</c>, where it logs a warning instead.
/// </summary>
/// <remarks>
/// Records are sealed with the key ring, so without a shared one an instance can't open another's. This can tell that
/// the key ring is persisted, not that every instance reads it from there.
/// </remarks>
internal static class SharedKeyRingCheck
{
    /// <summary>
    /// Checks that a host with a Redis connection persists its key ring.
    /// </summary>
    /// <param name="redisConfiguration">The configured Redis connection, or null when unset.</param>
    /// <param name="keyRingPersisted">Whether the host persists its data protection key ring.</param>
    /// <param name="environmentName">The host's environment name, for example <c>Production</c>.</param>
    /// <param name="logger">Takes the warning.</param>
    /// <exception cref="InvalidOperationException">A connection is set, the key ring is not persisted, and the host is not in <c>Development</c>.</exception>
    public static void Require(string? redisConfiguration, bool keyRingPersisted, string environmentName, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(redisConfiguration) || keyRingPersisted)
        {
            return;
        }

        if (CacheSecretSetting.RequiredIn(environmentName))
        {
            throw new InvalidOperationException(
                $"{IdempotencyOptions.RedisConfigurationKey} is set, but the data protection key ring is not persisted, so instances "
                + "can't open each other's idempotency records. Persist the key ring where every instance reads it, for example with "
                + $"PersistKeysToFileSystem on a shared volume, or remove {IdempotencyOptions.RedisConfigurationKey}.");
        }

        logger.LogWarning(
            "{Setting} is set, but the data protection key ring is not persisted, so each instance keeps its own idempotency "
            + "records in memory and a repeat that reaches another instance runs again.",
            IdempotencyOptions.RedisConfigurationKey);
    }
}
