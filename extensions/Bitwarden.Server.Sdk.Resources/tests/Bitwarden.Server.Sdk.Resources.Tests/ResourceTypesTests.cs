namespace Bitwarden.Server.Sdk.Resources.Tests;

/// <summary>
/// A resource's <c>type</c>: the record's name in lowercase kebab case, singular, unless the
/// record declares otherwise.
/// </summary>
public sealed class ResourceTypesTests
{
    [Theory]
    [InlineData("User", "user")]
    [InlineData("ApiKey", "api-key")]
    [InlineData("SsoConfig", "sso-config")]
    [InlineData("HTTPServer", "http-server")]
    [InlineData("SSO", "sso")]
    [InlineData("V2Key", "v2-key")]
    [InlineData("sendEmail", "send-email")]
    [InlineData("send-email", "send-email")]
    [InlineData("Users", "users")]
    [InlineData("", "")]
    public void KebabCase_Name_Converted(string name, string expected)
    {
        Assert.Equal(expected, ResourceTypes.KebabCase(name));
    }

    // A blank declaration names nothing, so the convention still applies.
    [Theory]
    [InlineData(typeof(ApiKey), "api-key")]
    [InlineData(typeof(Renamed), "gizmo")]
    [InlineData(typeof(BlankNamed), "blank-named")]
    public void For_Resource_TheDeclaredNameOrItsOwnInKebabCase(Type resource, string expected)
    {
        Assert.Equal(expected, ResourceTypes.For(resource));
    }

    [Fact]
    public void For_CalledTwice_SameString()
    {
        Assert.Same(ResourceTypes.For(typeof(ApiKey)), ResourceTypes.For(typeof(ApiKey)));
    }

    public sealed record ApiKey : Resource;

    [ResourceType("gizmo")]
    public sealed record Renamed : Resource;

    [ResourceType("  ")]
    public sealed record BlankNamed : Resource;
}
