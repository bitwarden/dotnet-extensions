namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

/// <summary>
/// A read of one resource is a <c>GET</c> by identifier that succeeds with <c>200 OK</c> and is a read, so it takes the read scope.
/// </summary>
public sealed class StandardReadOneAttributeTests
{
    [Fact]
    public void Defaults_GetByIdentifier()
    {
        var actual = new StandardReadOneAttribute();

        Assert.Equal(["GET"], actual.HttpMethods);
        Assert.Equal("{id}", actual.Template);
        Assert.Equal(200, actual.SuccessStatusCode);
        Assert.True(((IStandardOperation)actual).IsRead);
    }
}
