namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardCreateAttributeTests
{
    [Fact]
    public void Defaults_PostToTheCollection()
    {
        var actual = new StandardCreateAttribute();

        Assert.Equal(["POST"], actual.HttpMethods);
        Assert.Equal(string.Empty, actual.Template);
        Assert.Equal(201, actual.SuccessStatus(returnsValue: true));
        Assert.False(((IStandardOperation)actual).IsRead);
    }
}
