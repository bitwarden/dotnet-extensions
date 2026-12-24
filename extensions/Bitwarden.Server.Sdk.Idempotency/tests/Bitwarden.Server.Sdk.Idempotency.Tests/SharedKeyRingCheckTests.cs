using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.Idempotency.Tests;

/// <summary>
/// A Redis connection without a persisted key ring is refused outside Development and warned about in it.
/// </summary>
public sealed class SharedKeyRingCheckTests
{
    private const string Redis = "localhost:6379,user=shelf-service,password=secret-value";

    private readonly RecordingLogger<SharedKeyRingCheckTests> _logger = new();

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Require_RedisWithoutAPersistedKeyRing_OutsideDevelopment_Refused(string environment)
    {
        var refusal = Assert.Throws<InvalidOperationException>(
            () => SharedKeyRingCheck.Require(Redis, keyRingPersisted: false, environment, _logger));

        Assert.Equal(
            "Idempotency:Redis:Configuration is set, but the data protection key ring is not persisted, so instances can't open each "
            + "other's idempotency records. Persist the key ring where every instance reads it, for example with "
            + "PersistKeysToFileSystem on a shared volume, or remove Idempotency:Redis:Configuration.",
            refusal.Message);
        Assert.Empty(_logger.Recorded);
    }

    [Fact]
    public void Require_RedisWithoutAPersistedKeyRing_InDevelopment_LogsAWarning()
    {
        SharedKeyRingCheck.Require(Redis, keyRingPersisted: false, "Development", _logger);

        const string expected = "Idempotency:Redis:Configuration is set, but the data protection key ring is not persisted, so each instance "
            + "keeps its own idempotency records in memory and a repeat that reaches another instance runs again.";
        Assert.Equal([(LogLevel.Warning, expected)], _logger.Recorded);
    }

    [Theory]
    [InlineData(Redis, true, "Production")]
    [InlineData(Redis, true, "Development")]
    [InlineData(null, false, "Production")]
    [InlineData(" ", false, "Production")]
    [InlineData(null, false, "Development")]
    public void Require_WithAPersistedKeyRingOrWithoutRedis_AllowedWithoutAWarning(string? connection, bool persisted, string environment)
    {
        SharedKeyRingCheck.Require(connection, persisted, environment, _logger);

        Assert.Empty(_logger.Recorded);
    }
}
