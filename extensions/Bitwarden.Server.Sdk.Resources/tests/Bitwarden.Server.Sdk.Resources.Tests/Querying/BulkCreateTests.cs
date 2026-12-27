using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

/// <summary>
/// A bulk create's <c>lid</c> for each item, null where it carried none or there is no such item,
/// and the all-or-nothing mode it starts in.
/// </summary>
public sealed class BulkCreateTests
{
    [Fact]
    public void LocalIdAt_EachItem_ItsLocalIdOrNull()
    {
        var request = new BulkCreate<Widget> { Data = [new Widget(), new Widget(), new Widget()] };
        request.LocalIds = ["one", null, "three"];

        Assert.Equal("one", request.LocalIdAt(0));
        Assert.Null(request.LocalIdAt(1));
        Assert.Equal("three", request.LocalIdAt(2));
    }

    // Past the last item, or on a request built in code that was never read, there is no lid.
    [Fact]
    public void LocalIdAt_NoSuchItem_Null()
    {
        var request = new BulkCreate<Widget> { Data = [new Widget()] };

        Assert.Empty(request.LocalIds);
        Assert.Null(request.LocalIdAt(0));

        request.LocalIds = ["one"];

        Assert.Null(request.LocalIdAt(7));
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
