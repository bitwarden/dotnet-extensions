using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

/// <summary>
/// A bulk replace is a <c>POST</c> to <c>{collection}:bulk-replace</c> that succeeds with <c>200 OK</c>, all-or-nothing unless it says otherwise.
/// </summary>
public sealed class StandardBulkReplaceAttributeTests
{
    [Fact]
    public void Collection_Given_PostToItsSuffix()
    {
        var actual = new StandardBulkReplaceAttribute("api/v1/items");

        Assert.Equal(["POST"], actual.HttpMethods);
        Assert.Equal("~/api/v1/items:bulk-replace", actual.Template);
        Assert.Equal(200, actual.SuccessStatusCode);
        Assert.False(((IStandardOperation)actual).IsRead);
    }

    // The safer of the two modes, so an operation that says nothing never answers best-effort.
    [Fact]
    public void Supports_Default_IsAllOrNothing()
    {
        Assert.Equal(Atomicity.AllOrNothing, new StandardBulkReplaceAttribute("api/v1/items").Supports);
    }
}
