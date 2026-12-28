namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardDeleteAttributeTests
{
    [Fact]
    public void Defaults_DeleteByIdentifier()
    {
        var actual = new StandardDeleteAttribute();

        Assert.Equal(["DELETE"], actual.HttpMethods);
        Assert.Equal("{id}", actual.Template);
        Assert.Equal(204, actual.SuccessStatus(returnsValue: false));
        Assert.False(((IStandardOperation)actual).IsRead);
    }
}
