using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

/// <summary>
/// A bulk create's <c>lid</c> for each item, null where it carried none or there is no such item,
/// and the all-or-nothing mode it starts in.
/// </summary>
public sealed class BulkCreateTests
{
    [Fact]
    public void LidAt_EachItem_ItsLidOrNull()
    {
        var request = new BulkCreate<Widget> { Data = [new Widget(), new Widget(), new Widget()] };
        request.Lids = ["one", null, "three"];

        Assert.Equal("one", request.LidAt(0));
        Assert.Null(request.LidAt(1));
        Assert.Equal("three", request.LidAt(2));
    }

    // Past the last item, or on a request built in code that was never read, there is no lid.
    [Fact]
    public void LidAt_NoSuchItem_Null()
    {
        var request = new BulkCreate<Widget> { Data = [new Widget()] };

        Assert.Empty(request.Lids);
        Assert.Null(request.LidAt(0));

        request.Lids = ["one"];

        Assert.Null(request.LidAt(7));
    }

    [Fact]
    public void Atomicity_NotYetGranted_AllOrNothing()
    {
        Assert.Equal(Atomicity.AllOrNothing, new BulkCreate<Widget> { Data = [] }.Atomicity);
    }

    public sealed record Widget : Resource
    {
        public string? Name { get; init; }
    }
}
