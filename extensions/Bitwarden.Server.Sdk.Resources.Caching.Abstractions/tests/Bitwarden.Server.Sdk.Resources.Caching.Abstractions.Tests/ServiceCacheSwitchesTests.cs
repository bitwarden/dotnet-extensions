namespace Bitwarden.Server.Sdk.Resources.Caching.Abstractions.Tests;

public sealed class ServiceCacheSwitchesTests
{
    [Fact]
    public void AlwaysOn_CachesAndGuardsEverything()
    {
        Assert.True(ServiceCacheSwitches.AlwaysOn.Caches("widget-service", "widget"));
        Assert.True(ServiceCacheSwitches.AlwaysOn.GuardsWrites("widget-service", "widget"));
    }
}
