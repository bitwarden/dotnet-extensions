namespace Bitwarden.Server.Sdk.Client.Tests;

/// <summary>
/// A client that isn't configured stops the service at startup, naming every key that would have supplied what is
/// missing.
/// </summary>
public sealed class BitwardenClientOptionsValidatorTests
{
    private const string TimingOutOfBounds =
        "The widget-service client's Timeout must be positive (or infinite), and RefreshAt more than 0 and less than 1.";

    [Fact]
    public void Validate_NothingConfigured_NamesEveryKeyConventionsReads()
    {
        var result = new BitwardenClientOptionsValidator("Widget-Service").Validate("Widget-Service", new BitwardenClientOptions());

        Assert.True(result.Failed);
        Assert.Equal(
            "The Widget-Service client is not configured. "
            + "BaseAddress is missing; set Services:Widget-Service:BaseAddress, or services:widget-service:https:0, "
            + "services:widget-service:http:0, widget-service:baseUrl. "
            + "CallerName is missing; set Services:Widget-Service:CallerName, or Bitwarden:ServiceName. "
            + "IdentityUri is missing; set Services:Widget-Service:IdentityUri, or globalSettings:baseServiceUri:internalIdentity, "
            + "globalSettings:baseServiceUri:identity, Authentication:Schemes:Bearer:Authority. "
            + "CallerSecret is missing; set Services:Widget-Service:CallerSecret, or globalSettings:internalIdentityKey. "
            + "Or give it a private key instead: Services:Widget-Service:CallerKey or Bitwarden:ClientKey.",
            result.FailureMessage);
    }

    [Fact]
    public void Validate_EverythingConfigured_Succeeds()
    {
        var result = new BitwardenClientOptionsValidator("widget-service").Validate("widget-service", Configured());

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validate_ABaseAddressThatIsNotAbsolute_IsRefused()
    {
        var options = Configured();
        options.BaseAddress = "widget.invalid";

        var result = new BitwardenClientOptionsValidator("widget-service").Validate("widget-service", options);

        Assert.Equal("The widget-service client's BaseAddress is not an absolute URI: 'widget.invalid'.", result.FailureMessage);
    }

    [Theory]
    [InlineData(0, 0.8)]
    [InlineData(-5, 0.8)]
    [InlineData(30_000, 0)]
    [InlineData(30_000, 1)]
    [InlineData(30_000, double.NaN)]
    public void Validate_TimeoutAndRefreshAt_RefusedOutOfBounds(int timeoutMilliseconds, double refreshAt)
    {
        var options = Configured();
        options.Timeout = TimeSpan.FromMilliseconds(timeoutMilliseconds);
        options.RefreshAt = refreshAt;

        var result = new BitwardenClientOptionsValidator("widget-service").Validate("widget-service", options);

        Assert.Equal(TimingOutOfBounds, result.FailureMessage);
    }

    [Theory]
    [InlineData(-1, 0.8)]
    [InlineData(30_000, 0.8)]
    public void Validate_TimeoutAndRefreshAt_AcceptedWithinBounds(int timeoutMilliseconds, double refreshAt)
    {
        var options = Configured();
        options.Timeout = TimeSpan.FromMilliseconds(timeoutMilliseconds);
        options.RefreshAt = refreshAt;

        var result = new BitwardenClientOptionsValidator("widget-service").Validate("widget-service", options);

        Assert.True(result.Succeeded);
    }

    private static BitwardenClientOptions Configured() => new()
    {
        BaseAddress = "http://widget.invalid",
        CallerName = "gadget-service",
        IdentityUri = "http://identity.invalid",
        CallerSecret = "a-secret",
    };
}
