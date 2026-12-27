using Bitwarden.Server.Sdk.Resources.Endpoints;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

/// <summary>
/// A page's links lead back to the same address and query, with only the page replaced.
/// </summary>
public sealed class PageLinkBuilderTests
{
    [Fact]
    public void Link_RequestQuery_KeptWithThePageReplaced()
    {
        var request = Request(pathBase: string.Empty, "?sort=-name&page[number]=2&page[size]=10");

        var link = PageLinkBuilder.Link(request, new Page { Number = 2, Size = 10 }, 3);

        Assert.Equal("/api/v1/items?sort=-name&page[number]=3&page[size]=10", link);
    }

    // A service mapped below a path base is reached through it, so its links must name it.
    [Fact]
    public void Link_ServiceBelowAPathBase_LinkIncludesIt()
    {
        var request = Request(pathBase: "/widget-service", "?page[number]=1");

        var links = PageLinkBuilder.Links(request, new Page { Number = 1, Size = 10 }, 2);

        Assert.Equal("/widget-service/api/v1/items?page[number]=1&page[size]=10", links.First);
        Assert.Equal("/widget-service/api/v1/items?page[number]=2&page[size]=10", links.Next);
    }

    [Theory]
    [InlineData(9, 3, 3)]
    [InlineData(3, 3, 2)]
    [InlineData(2, 0, 1)]
    public void Links_PageAfterTheFirst_PrevIsAnExistingPage(int number, int last, int expected)
    {
        var request = Request(pathBase: string.Empty, $"?page[number]={number}");

        var links = PageLinkBuilder.Links(request, new Page { Number = number, Size = 10 }, last);

        Assert.Equal($"/api/v1/items?page[number]={expected}&page[size]=10", links.Prev);
    }

    [Fact]
    public void Links_FirstPage_NoPrev()
    {
        var request = Request(pathBase: string.Empty, "?page[number]=1");

        var links = PageLinkBuilder.Links(request, new Page { Number = 1, Size = 10 }, 3);

        Assert.Null(links.Prev);
    }

    [Fact]
    public void Links_LastPage_NoNext()
    {
        var request = Request(pathBase: string.Empty, "?page[number]=3");

        var links = PageLinkBuilder.Links(request, new Page { Number = 3, Size = 10 }, 3);

        Assert.Null(links.Next);
    }

    [Fact]
    public void Link_ReservedCharactersInTheQuery_Escaped()
    {
        var request = Request(pathBase: string.Empty, "?filter[name]=a%26b");

        var link = PageLinkBuilder.Link(request, new Page { Number = 1, Size = 10 }, 1);

        Assert.Equal("/api/v1/items?filter%5Bname%5D=a%26b&page[number]=1&page[size]=10", link);
    }

    [Fact]
    public void Link_ParameterWithSeveralValues_RepeatedOncePerValue()
    {
        var request = Request(pathBase: string.Empty, "?tag=one&tag=two");

        var link = PageLinkBuilder.Link(request, new Page { Number = 1, Size = 10 }, 1);

        Assert.Equal("/api/v1/items?tag=one&tag=two&page[number]=1&page[size]=10", link);
    }

    private static HttpRequest Request(string pathBase, string query)
    {
        var http = new DefaultHttpContext();
        http.Request.PathBase = pathBase;
        http.Request.Path = "/api/v1/items";
        http.Request.QueryString = new QueryString(query);

        return http.Request;
    }
}
