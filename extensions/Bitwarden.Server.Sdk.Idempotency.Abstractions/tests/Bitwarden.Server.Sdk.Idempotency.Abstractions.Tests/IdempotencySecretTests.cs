using Bitwarden.Server.Sdk.CryptoPrimitives;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;

namespace Bitwarden.Server.Sdk.Idempotency.Abstractions.Tests;

public sealed class IdempotencySecretTests
{
    private static readonly CacheSecret Secret = new(Enumerable.Repeat((byte)1, CacheSecret.Length).ToArray());

    // A wire-contract constant: a deployment sets it by this name.
    [Fact]
    public void SecretKey_IsIdempotencySecret()
    {
        Assert.Equal("Idempotency:Secret", IdempotencySecret.SecretKey);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("development")]
    public void ReadSecret_UnsetInDevelopment_IsTheDevelopmentSecret(string environment)
    {
        Assert.Equal(CacheSecret.Development, IdempotencySecret.ReadSecret(Configuration(null), environment, "test-service").Value);
        Assert.Equal(CacheSecret.Development, IdempotencySecret.ReadSecret(Configuration(" "), environment, "test-service").Value);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Testing")]
    [InlineData("QA")]
    public void ReadSecret_UnsetOutsideDevelopment_Throws(string environment)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => IdempotencySecret.ReadSecret(Configuration(null), environment, "test-service"));

        Assert.Equal("Idempotency:Secret must be set outside Development.", exception.Message);
    }

    [Fact]
    public void ReadSecret_TheDevelopmentSecretOutsideDevelopment_Throws()
    {
        var value = Base64(CacheSecret.Development);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            IdempotencySecret.ReadSecret(Configuration(value), "Production", "test-service"));

        Assert.Equal("Idempotency:Secret may not be the development secret outside Development.", exception.Message);
    }

    [Fact]
    public void ReadSecret_TheDevelopmentSecretInDevelopment_IsAllowed()
    {
        Assert.Equal(CacheSecret.Development, IdempotencySecret.ReadSecret(Configuration(Base64(CacheSecret.Development)), "Development", "test-service").Value);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void ReadSecret_ReadsBase64(string environment)
    {
        Assert.Equal(Secret, IdempotencySecret.ReadSecret(Configuration(Base64(Secret)), environment, "test-service").Value);
    }

    // Neither the message nor an inner exception quotes what was configured.
    [Theory]
    [InlineData("not base64!", "Production")]
    [InlineData("AAAA", "Production")]
    [InlineData("AQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEB", "Development")]
    public void ReadSecret_NotBase64OfThirtyTwoBytes_Throws(string value, string environment)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => IdempotencySecret.ReadSecret(Configuration(value), environment, "test-service"));

        Assert.Equal("Idempotency:Secret is not base64 of 32 bytes.", exception.Message);
        Assert.DoesNotContain(value, exception.ToString());
        Assert.Null(exception.InnerException);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void ReadSecret_ABlankServiceName_Throws(string? serviceName)
    {
        var exception = Assert.ThrowsAny<ArgumentException>(
            () => IdempotencySecret.ReadSecret(Configuration(Base64(Secret)), "Production", serviceName!));

        Assert.Equal("serviceName", exception.ParamName);
    }

    [Fact]
    public void ReadSecret_NullArguments_Throw()
    {
        Assert.Equal(
            "configuration",
            Assert.Throws<ArgumentNullException>(() => IdempotencySecret.ReadSecret(null!, "Production", "test-service")).ParamName);
        Assert.Equal(
            "environmentName",
            Assert.Throws<ArgumentNullException>(() => IdempotencySecret.ReadSecret(Configuration(null), null!, "test-service")).ParamName);
    }

    // Only ReadSecret, which checks the secret, makes one.
    [Fact]
    public void Constructor_IsNotPublic()
    {
        Assert.Empty(typeof(IdempotencySecret).GetConstructors());
    }

    [Fact]
    public void ToString_NeverWritesTheSecret()
    {
        var secret = new IdempotencySecret(Secret, "test-service");

        Assert.Equal("[idempotency secret]", secret.ToString());
        Assert.Equal("[idempotency secret]", $"{secret}");
        Assert.DoesNotContain(Base64(Secret), secret.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Value_IsNotPublic()
    {
        Assert.Null(typeof(IdempotencySecret).GetProperty(nameof(IdempotencySecret.Value)));
    }

    [Fact]
    public void Value_IsTheSecretGiven()
    {
        Assert.Equal(Secret, new IdempotencySecret(Secret, "test-service").Value);
    }

    internal static IConfiguration Configuration(string? secret) => new SecretOnly(secret);

    internal static string Base64(CacheSecret secret) => Convert.ToBase64String(secret.AsSpan());

    private sealed class SecretOnly(string? secret) : IConfiguration
    {
        public string? this[string key]
        {
            get => key == IdempotencySecret.SecretKey ? secret : null;
            set => throw new NotSupportedException();
        }

        public IEnumerable<IConfigurationSection> GetChildren() => [];

        public IChangeToken GetReloadToken() => throw new NotSupportedException();

        public IConfigurationSection GetSection(string key) => throw new NotSupportedException();
    }
}
