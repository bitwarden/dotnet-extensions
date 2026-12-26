namespace Bitwarden.Server.Sdk.Authorization.Tests;

public sealed class NamesOrganizationAttributeTests
{
    // The path's {organizationId}, as the API standards name an organization's identifier.
    [Fact]
    public void RouteValue_IsOrganizationId()
    {
        Assert.Equal("organizationId", NamesOrganizationAttribute.RouteValue);
    }

    [Fact]
    public void TheDeclaration_IsMadeOnceOnAnOperation()
    {
        var usage = (AttributeUsageAttribute)Attribute.GetCustomAttribute(
            typeof(NamesOrganizationAttribute), typeof(AttributeUsageAttribute))!;

        Assert.Equal(AttributeTargets.Method, usage.ValidOn);
        Assert.False(usage.AllowMultiple);
    }
}
