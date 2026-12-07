using static Bitwarden.Server.Sdk.RateLimiting.Tests.IpRateLimitingTests;

namespace Bitwarden.Server.Sdk.RateLimiting.Tests;

/// <summary>
/// One limit's defaults: every request, a minute, no allowance until one is given, and every grant counted.
/// </summary>
public sealed class IpRateLimitRuleTests
{
    [Fact]
    public void Defaults_EveryRequestPerMinute_NoGrantsNamed()
    {
        var rule = new IpRateLimitRule();

        Assert.Equal("*", rule.Endpoint);
        Assert.Equal("1m", rule.Period);
        Assert.Empty(rule.Grants);
    }

    [Fact]
    public async Task WithoutALimit_EveryRequestIsRefused()
    {
        var limits = Limits(new IpRateLimitOptions { GeneralRules = [new IpRateLimitRule()] });

        Assert.Equal(429, await Send(limits, "GET", "/a"));
    }
}
