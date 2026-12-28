namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardReadManyAttributeTests
{
    [Fact]
    public void Defaults_GetOnTheCollection()
    {
        var actual = new StandardReadManyAttribute();

        Assert.Equal(["GET"], actual.HttpMethods);
        Assert.Equal("", actual.Template);
        Assert.Equal(200, actual.SuccessStatus(returnsValue: true));
        Assert.True(((IStandardOperation)actual).IsRead);
    }
}
