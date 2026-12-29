namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardReadOneAttributeTests
{
    [Fact]
    public void Defaults_GetByIdentifier()
    {
        var actual = new StandardReadOneAttribute();

        Assert.Equal(["GET"], actual.HttpMethods);
        Assert.Equal("{id}", actual.Template);
        Assert.Equal(200, actual.SuccessStatus(returnsValue: true));
        Assert.True(((IStandardOperation)actual).IsRead);
    }
}
