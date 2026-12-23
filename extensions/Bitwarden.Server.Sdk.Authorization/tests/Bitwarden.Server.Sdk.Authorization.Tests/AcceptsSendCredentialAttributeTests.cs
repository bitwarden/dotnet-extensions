namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// [AcceptsSendCredential]: a marker on one operation, which is what the platform reads to accept a Send's token there.
/// </summary>
public sealed class AcceptsSendCredentialAttributeTests
{
    [Fact]
    public void TheDeclaration_IsMadeOnceOnAnOperation()
    {
        var usage = (AttributeUsageAttribute)Attribute.GetCustomAttribute(
            typeof(AcceptsSendCredentialAttribute), typeof(AttributeUsageAttribute))!;

        Assert.Equal(AttributeTargets.Method, usage.ValidOn);
        Assert.False(usage.AllowMultiple);
    }
}
