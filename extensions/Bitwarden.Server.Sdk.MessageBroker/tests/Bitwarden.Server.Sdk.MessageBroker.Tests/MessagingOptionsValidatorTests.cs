using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public class MessagingOptionsValidatorTests
{
    [Fact]
    public void ANegativeMaxLockRenewalDurationIsRefused()
    {
        var result = new MessagingOptionsValidator().Validate(null, new MessagingOptions
        {
            MaxLockRenewalDuration = TimeSpan.FromSeconds(-1),
        });

        Assert.Equal(["MaxLockRenewalDuration cannot be negative."], result.Failures);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("amqp://bitwarden:password@localhost:5672/")]
    public void TrustingInternalAuthoritiesWithoutAnAmqpsBrokerIsRefused(string? rabbitUri)
    {
        var result = new MessagingOptionsValidator().Validate(null, new MessagingOptions
        {
            RabbitUri = rabbitUri,
            TrustInternalAuthorities = true,
        });

        Assert.Equal(
            ["TrustInternalAuthorities is set, but RabbitUri isn't an amqps address; set an amqps RabbitUri for a broker that serves a certificate from an internal authority."],
            result.Failures);
    }

    [Fact]
    public void TrustingInternalAuthoritiesForAnAmqpsBrokerIsAccepted()
    {
        var result = new MessagingOptionsValidator().Validate(null, new MessagingOptions
        {
            RabbitUri = "amqps://bitwarden:password@rabbitmq.bitwarden.svc:5671/",
            TrustInternalAuthorities = true,
        });

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void AZeroMaxLockRenewalDurationIsAccepted()
    {
        var result = new MessagingOptionsValidator().Validate(null, new MessagingOptions
        {
            MaxLockRenewalDuration = TimeSpan.Zero,
        });

        Assert.True(result.Succeeded);
    }
}
