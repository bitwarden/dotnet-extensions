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
