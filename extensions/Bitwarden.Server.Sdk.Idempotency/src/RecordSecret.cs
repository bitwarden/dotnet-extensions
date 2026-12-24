using Bitwarden.Server.Sdk.CryptoPrimitives;
using Bitwarden.Server.Sdk.Resources.Caching;

namespace Bitwarden.Server.Sdk.Idempotency;

/// <summary>
/// The secret records' storage keys and request fingerprints are derived with, read from
/// <see cref="IdempotencyOptions.RecordSecretKey"/>.
/// </summary>
/// <param name="value">The secret (<see cref="Read"/>).</param>
internal sealed class RecordSecret(CacheSecret value)
{
    /// <summary>
    /// The secret, or <see cref="CacheSecret.Development"/> when none is configured and none is required.
    /// </summary>
    public CacheSecret Value { get; } = value;

    /// <summary>
    /// Reads the configured secret, required outside <c>Development</c> when a Redis connection is configured.
    /// </summary>
    /// <param name="value">The configured secret, or null when unset.</param>
    /// <param name="redisConfiguration">The configured Redis connection, or null when unset.</param>
    /// <param name="environmentName">The host's environment name, for example <c>Production</c>.</param>
    /// <exception cref="InvalidOperationException">
    /// The secret is required and is unset or <see cref="CacheSecret.Development"/>, or is not base64 of
    /// <see cref="CacheSecret.Length"/> bytes. The message names the setting, never the value.
    /// </exception>
    public static CacheSecret Read(string? value, string? redisConfiguration, string environmentName) =>
        CacheSecretSetting.Read(
            value,
            IdempotencyOptions.RecordSecretKey,
            required: CacheSecretSetting.RequiredIn(environmentName) && !string.IsNullOrWhiteSpace(redisConfiguration),
            requiredWhen: $"when {IdempotencyOptions.RedisConfigurationKey} is set");
}
