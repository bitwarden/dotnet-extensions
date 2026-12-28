using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardBulkUpdateAttributeTests
{
    [Fact]
    public void Collection_Given_PostToItsSuffix()
    {
        var actual = new StandardBulkUpdateAttribute("api/v1/items");

        Assert.Equal(["POST"], actual.HttpMethods);
        Assert.Equal("~/api/v1/items:bulk-update", actual.Template);
        Assert.Equal(200, actual.SuccessStatus(returnsValue: true));
        Assert.False(((IStandardOperation)actual).IsRead);
    }

    [Fact]
    public void Defaults_AllOrNothingTargetedEitherWay()
    {
        var actual = new StandardBulkUpdateAttribute("api/v1/items");

        Assert.Equal(Atomicity.AllOrNothing, actual.Supports);
        Assert.Equal(Targeting.Either, actual.Targeting);
    }
}
