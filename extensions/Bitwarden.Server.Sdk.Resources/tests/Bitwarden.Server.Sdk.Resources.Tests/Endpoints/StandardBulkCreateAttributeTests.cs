using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

/// <summary>
/// A bulk create is a <c>POST</c> to <c>{collection}:bulk-create</c> that succeeds with <c>200 OK</c>, all-or-nothing unless it says otherwise.
/// </summary>
public sealed class StandardBulkCreateAttributeTests
{
    [Fact]
    public void Collection_Given_PostToItsSuffix()
    {
        var actual = new StandardBulkCreateAttribute("api/v1/items");

        Assert.Equal(["POST"], actual.HttpMethods);
        Assert.Equal("~/api/v1/items:bulk-create", actual.Template);
        Assert.Equal(200, actual.SuccessStatusCode);
        Assert.False(((IStandardOperation)actual).IsRead);
    }

    // A stray slash on either end cannot double the separator or make the suffix a segment.
    [Fact]
    public void Collection_WithSlashes_IsTrimmed()
    {
        Assert.Equal("~/api/v1/items:bulk-create", new StandardBulkCreateAttribute("/api/v1/items/").Template);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Collection_Blank_Refused(string collection)
    {
        var actual = Assert.ThrowsAny<ArgumentException>(() => new StandardBulkCreateAttribute(collection));

        Assert.Equal("collection", actual.ParamName);
    }

    // The safer of the two modes, so an operation that says nothing never answers best-effort.
    [Fact]
    public void Supports_Default_IsAllOrNothing()
    {
        Assert.Equal(Atomicity.AllOrNothing, new StandardBulkCreateAttribute("api/v1/items").Supports);
    }

    [Fact]
    public void Supports_Set_IsKept()
    {
        var actual = new StandardBulkCreateAttribute("api/v1/items") { Supports = Atomicity.AllOrNothing | Atomicity.BestEffort };

        Assert.Equal(Atomicity.AllOrNothing | Atomicity.BestEffort, actual.Supports);
    }
}
