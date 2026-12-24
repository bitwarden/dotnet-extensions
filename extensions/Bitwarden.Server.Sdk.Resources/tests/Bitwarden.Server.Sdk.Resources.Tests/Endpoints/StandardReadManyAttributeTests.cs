namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

/// <summary>
/// A read of a collection is a <c>GET</c> on the collection that succeeds with <c>200 OK</c> and is a read, so it takes the read scope.
/// </summary>
public sealed class StandardReadManyAttributeTests
{
    [Fact]
    public void Defaults_GetOnTheCollection()
    {
        var actual = new StandardReadManyAttribute();

        Assert.Equal(["GET"], actual.HttpMethods);
        Assert.Equal("", actual.Template);
        Assert.Equal(200, actual.SuccessStatusCode);
        Assert.True(((IStandardOperation)actual).IsRead);
    }
}
