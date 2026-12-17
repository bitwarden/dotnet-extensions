using System.ComponentModel;
using System.Reflection;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

/// <summary>
/// <c>page[size]</c>: what the caller asks for, else the size the operation declares, else the
/// platform's default; and an unset value is the default rather than zero.
/// </summary>
public sealed class PageSizeTests
{
    [Fact]
    public void Default_IsThePlatformsDefaultSize()
    {
        Assert.Equal(Page.DefaultSize, default(PageSize).Value);
    }

    [Fact]
    public void Value_ConvertsAndPrintsAsTheSize()
    {
        var actual = new PageSize(20);

        Assert.Equal(20, (int)actual);
        Assert.Equal("20", actual.ToString());
    }

    [Fact]
    public async Task BindAsync_Size_IsRead()
    {
        Assert.Equal(10, (await PageSize.BindAsync(Request("?page[size]=10"), Parameter(nameof(Declared)))).Value);
    }

    [Fact]
    public async Task BindAsync_AbsentWithADeclaredSize_IsTheDeclaredSize()
    {
        Assert.Equal(25, (await PageSize.BindAsync(Request(string.Empty), Parameter(nameof(Declared)))).Value);
    }

    [Fact]
    public async Task BindAsync_AbsentWithoutADeclaredSize_IsThePlatformsDefault()
    {
        Assert.Equal(Page.DefaultSize, (await PageSize.BindAsync(Request(string.Empty), Parameter(nameof(Undeclared)))).Value);
    }

    [Fact]
    public void Maximum_Undeclared_IsThePlatformsMaximum()
    {
        Assert.Equal(Page.MaximumSize, default(PageSize).Maximum);
        Assert.Equal(Page.MaximumSize, new PageSize(20).Maximum);
    }

    [Fact]
    public async Task BindAsync_DeclaredMaximum_IsCarried()
    {
        var actual = await PageSize.BindAsync(Request("?page[size]=5000"), Parameter(nameof(Large)));

        Assert.Equal(5000, actual.Value);
        Assert.Equal(1000, actual.Maximum);
    }

    [Fact]
    public async Task BindAsync_AbsentWithADeclaredMaximum_IsTheDefaultWithTheMaximum()
    {
        var actual = await PageSize.BindAsync(Request(string.Empty), Parameter(nameof(Large)));

        Assert.Equal(Page.DefaultSize, actual.Value);
        Assert.Equal(1000, actual.Maximum);
    }

    [Fact]
    public async Task BindAsync_AbsentWithoutDeclarations_IsDefault()
    {
        Assert.Equal(default, await PageSize.BindAsync(Request(string.Empty), Parameter(nameof(Undeclared))));
    }

    [Fact]
    public async Task BindAsync_PageNumberPastTheFarthestPageAtTheDeclaredMaximum_IsRefused()
    {
        var number = typeof(PageSizeTests).GetMethod(nameof(LargeList), BindingFlags.NonPublic | BindingFlags.Static)!.GetParameters()[0];

        await PageNumber.BindAsync(Request($"?page[number]={int.MaxValue / 1000}"), number);
        var actual = await Assert.ThrowsAsync<InvalidQueryException>(async () =>
            await PageNumber.BindAsync(Request($"?page[number]={(int.MaxValue / 1000) + 1}"), number));

        Assert.Equal(
            $"The 'page[number]' parameter must be a whole number from 1 to {int.MaxValue / 1000}, not '{(int.MaxValue / 1000) + 1}'.",
            Assert.Single(actual.Errors).Detail);
    }

    [Fact]
    public void Constructor_MaximumLessThanOne_IsRefused()
    {
        var actual = Assert.Throws<ArgumentOutOfRangeException>(() => new PageSize(5, 0));

        Assert.Equal("maximum", actual.ParamName);
    }

    [Fact]
    public async Task BindAsync_NotAWholeNumber_IsRefused()
    {
        var actual = await Assert.ThrowsAsync<InvalidQueryException>(async () => await PageSize.BindAsync(Request("?page[size]=1.5"), Parameter(nameof(Undeclared))));

        Assert.Equal("The 'page[size]' parameter must be a whole number of 1 or more.", actual.Message);
    }

    private static DefaultHttpContext Request(string query)
    {
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString(query);
        return context;
    }

    private static ParameterInfo Parameter(string handler) =>
        typeof(PageSizeTests).GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Static)!.GetParameters()[0];

    private static void Declared([DefaultValue(25)] PageSize size)
    {
    }

    private static void Undeclared(PageSize size)
    {
    }

    private static void Large([MaximumPageSize(1000)] PageSize size)
    {
    }

    private static void LargeList(PageNumber number, [MaximumPageSize(1000)] PageSize size)
    {
    }
}
