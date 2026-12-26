namespace Bitwarden.Server.Sdk.Authorization.Tests;

public sealed class NamesProviderAttributeTests
{
    // The path's {providerId}, as the API standards name a provider's identifier.
    [Fact]
    public void RouteValue_IsProviderId()
    {
        Assert.Equal("providerId", NamesProviderAttribute.RouteValue);
    }

    [Fact]
    public void TheDeclaration_IsMadeOnceOnAnOperation()
    {
        var usage = (AttributeUsageAttribute)Attribute.GetCustomAttribute(
            typeof(NamesProviderAttribute), typeof(AttributeUsageAttribute))!;

        Assert.Equal(AttributeTargets.Method, usage.ValidOn);
        Assert.False(usage.AllowMultiple);
    }
}
