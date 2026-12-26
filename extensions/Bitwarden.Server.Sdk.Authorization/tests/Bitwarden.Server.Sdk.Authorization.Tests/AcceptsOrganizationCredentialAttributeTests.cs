namespace Bitwarden.Server.Sdk.Authorization.Tests;

public sealed class AcceptsOrganizationCredentialAttributeTests
{
    [Fact]
    public void Constructor_KeepsTheScope()
    {
        Assert.Equal("widgets.organization", new AcceptsOrganizationCredentialAttribute("widgets.organization").Scope);
    }

    // Accepted under no scope would accept every organization credential: refused where it is declared.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_NoScope_Throws(string? scope)
    {
        var refusal = Assert.Throws<ArgumentException>(() => new AcceptsOrganizationCredentialAttribute(scope!));

        Assert.Equal("scope", refusal.ParamName);
        Assert.Equal("An organization credential is accepted under a scope. (Parameter 'scope')", refusal.Message);
    }

    [Fact]
    public void TheDeclaration_IsMadeOnceOnAnOperation()
    {
        var usage = (AttributeUsageAttribute)Attribute.GetCustomAttribute(
            typeof(AcceptsOrganizationCredentialAttribute), typeof(AttributeUsageAttribute))!;

        Assert.Equal(AttributeTargets.Method, usage.ValidOn);
        Assert.False(usage.AllowMultiple);
    }
}
