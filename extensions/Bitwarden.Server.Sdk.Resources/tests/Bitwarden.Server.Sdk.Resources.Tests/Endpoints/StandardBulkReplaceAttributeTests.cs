using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardBulkReplaceAttributeTests
{
    [Fact]
    public void Collection_Given_PostToItsSuffix()
    {
        var actual = new StandardBulkReplaceAttribute("api/v1/items");

        Assert.Equal(["POST"], actual.HttpMethods);
        Assert.Equal("~/api/v1/items:bulk-replace", actual.Template);
        Assert.Equal(200, actual.SuccessStatus(returnsValue: true));
        Assert.False(((IStandardOperation)actual).IsRead);
    }

    [Fact]
    public void Supports_Default_IsAllOrNothing()
    {
        Assert.Equal(Atomicity.AllOrNothing, new StandardBulkReplaceAttribute("api/v1/items").Supports);
    }

    [Fact]
    public void Targeting_Always_IsEither()
    {
        Assert.Equal(Targeting.Either, ((IBulkOperation)new StandardBulkReplaceAttribute("api/v1/items")).Targeting);
    }
}
