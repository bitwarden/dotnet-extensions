namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

/// <summary>
/// A create is a <c>POST</c> to the collection that succeeds with <c>201 Created</c> and is not a read.
/// </summary>
public sealed class StandardCreateAttributeTests
{
    [Fact]
    public void Defaults_PostToTheCollection()
    {
        var actual = new StandardCreateAttribute();

        Assert.Equal(["POST"], actual.HttpMethods);
        Assert.Equal(string.Empty, actual.Template);
        Assert.Equal(201, actual.SuccessStatusCode);
        Assert.False(((IStandardOperation)actual).IsRead);
    }
}
