namespace Bitwarden.Server.Sdk.Resources.Caching.Abstractions.Tests;

public sealed class ServiceCacheFlagsTests
{
    [Fact]
    public void OffFor_EveryServiceThenTheServiceThenTheResource()
    {
        Assert.Equal(
            ["disable-service-cache", "disable-service-cache.widget-service", "disable-service-cache.widget-service.widget"],
            ServiceCacheFlags.OffFor("widget-service", "widget"));
    }

    [Fact]
    public void WriteGuardOffFor_EveryServiceThenTheServiceThenTheResource()
    {
        Assert.Equal(
            [
                "disable-service-cache-write-guard",
                "disable-service-cache-write-guard.widget-service",
                "disable-service-cache-write-guard.widget-service.widget",
            ],
            ServiceCacheFlags.WriteGuardOffFor("widget-service", "widget"));
    }

    // Names joined with '-' could name another service's resource; the levels are '.'-separated, which no name may use.
    [Fact]
    public void OffFor_NamesThatJoinAlike_GiveDifferentFlags()
    {
        Assert.NotEqual(
            ServiceCacheFlags.OffFor("widget-service", "part")[2],
            ServiceCacheFlags.OffFor("widget", "service-part")[2]);
    }

    [Theory]
    [InlineData("", "widget", "service")]
    [InlineData("widget-service", " ", "resource")]
    public void OffFor_NoName_Throws(string service, string resource, string refused)
    {
        var exception = Assert.Throws<ArgumentException>(() => ServiceCacheFlags.OffFor(service, resource));

        Assert.Equal(
            $"The value cannot be an empty string or composed entirely of whitespace. (Parameter '{refused}')",
            exception.Message);
    }

    [Theory]
    [InlineData("widget.service", "part", "service")]
    [InlineData("widget", "service.part", "resource")]
    [InlineData("widget:service", "part", "service")]
    public void OffFor_ANameThatCouldBeConfused_Throws(string service, string resource, string refused)
    {
        var exception = Assert.Throws<ArgumentException>(() => ServiceCacheFlags.OffFor(service, resource));

        Assert.Equal($"A name in a key may not contain ':', '{{', '}}' or '.'. (Parameter '{refused}')", exception.Message);
    }

    [Theory]
    [InlineData("widget.service", "part", "service")]
    [InlineData("widget", "service.part", "resource")]
    public void WriteGuardOffFor_ANameThatCouldBeConfused_Throws(string service, string resource, string refused)
    {
        var exception = Assert.Throws<ArgumentException>(() => ServiceCacheFlags.WriteGuardOffFor(service, resource));

        Assert.Equal($"A name in a key may not contain ':', '{{', '}}' or '.'. (Parameter '{refused}')", exception.Message);
    }
}
