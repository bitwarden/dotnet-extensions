
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

/// <summary>
/// A cursor page is sized by the same rules as an offset page.
/// </summary>
public sealed class CursorPageTests
{
    [Fact]
    public void Size_MoreThanTheMaximum_IsTheMaximum()
    {
        Assert.Equal(Page.MaximumSize, new CursorPage { Size = int.MaxValue }.Size);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Size_LessThanOne_IsRefused(int size)
    {
        var actual = Assert.Throws<InvalidQueryException>(() => new CursorPage { Size = size });

        Assert.Equal("The 'page[size]' parameter must be a whole number of 1 or more.", actual.Message);
    }

    [Fact]
    public void Size_OperationsOwnMaximum_IsTheCeiling()
    {
        var page = new CursorPage(new PageSize(int.MaxValue, 1000)) { After = "cursor" };

        Assert.Equal(1000, page.Size);
        Assert.Equal(1000, page.SizeLimit);
        Assert.Equal("cursor", page.After);
    }
}
