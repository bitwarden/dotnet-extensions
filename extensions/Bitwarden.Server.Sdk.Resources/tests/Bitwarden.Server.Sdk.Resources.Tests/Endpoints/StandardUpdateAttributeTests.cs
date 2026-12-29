namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardUpdateAttributeTests
{
    [Fact]
    public void Defaults_PutByIdentifier()
    {
        var actual = new StandardUpdateAttribute();

        Assert.Equal(["PUT"], actual.HttpMethods);
        Assert.Equal("{id}", actual.Template);
        Assert.Equal(200, actual.SuccessStatus(returnsValue: true));
        Assert.False(((IStandardOperation)actual).IsRead);
    }
}
