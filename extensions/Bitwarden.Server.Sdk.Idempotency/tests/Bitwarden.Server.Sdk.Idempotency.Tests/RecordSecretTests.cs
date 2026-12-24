using Bitwarden.Server.Sdk.CryptoPrimitives;

namespace Bitwarden.Server.Sdk.Idempotency.Tests;

public sealed class RecordSecretTests
{
    private const string Redis = "127.0.0.1:1";

    private static readonly CacheSecret Secret = new(Enumerable.Repeat((byte)7, CacheSecret.Length).ToArray());

    [Theory]
    [InlineData(Redis, "Production")]
    [InlineData(null, "Production")]
    [InlineData(Redis, "Development")]
    public void Read_WithASecret_IsThatSecret(string? redis, string environment)
    {
        Assert.Equal(Secret, RecordSecret.Read(Secret.ToBase64(), redis, environment));
    }

    [Theory]
    [InlineData(Redis, "Development")]
    [InlineData(null, "Production")]
    [InlineData(" ", "Production")]
    public void Read_UnsetInDevelopmentOrWithoutRedis_IsTheDevelopmentSecret(string? redis, string environment)
    {
        Assert.Equal(CacheSecret.Development, RecordSecret.Read(null, redis, environment));
    }

    [Fact]
    public void Read_UnsetWithRedisOutsideDevelopment_Throws()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => RecordSecret.Read(null, Redis, "Production"));

        Assert.Equal(
            "Idempotency:RecordSecret must be set when Idempotency:Redis:Configuration is set outside Development.",
            exception.Message);
    }

    [Fact]
    public void Read_TheDevelopmentSecretWithRedisOutsideDevelopment_Throws()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => RecordSecret.Read(CacheSecret.Development.ToBase64(), Redis, "Production"));

        Assert.Equal(
            "Idempotency:RecordSecret may not be the development secret when Idempotency:Redis:Configuration is set outside Development.",
            exception.Message);
    }
}
