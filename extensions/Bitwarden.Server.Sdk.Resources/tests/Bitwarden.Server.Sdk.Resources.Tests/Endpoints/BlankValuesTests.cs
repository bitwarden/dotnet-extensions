using Bitwarden.Server.Sdk.Resources.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class BlankValuesTests
{
    [Theory]
    [InlineData("")]
    [InlineData("%20")]
    [InlineData("%09%20")]
    public void BindAsNone_BlankQueryValue_None(string blank)
    {
        var arguments = Bind($"?q={blank}", route: "x", header: "x");

        Assert.Null(arguments[1]);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void BindAsNone_BlankHeaderOrRouteValue_None(string blank)
    {
        var arguments = Bind("?q=x", route: blank, header: blank);

        Assert.Null(arguments[0]);
        Assert.Null(arguments[2]);
    }

    [Theory]
    [InlineData("?q=a&q=b", "a")]
    [InlineData("?q=a&q=", "a")]
    [InlineData("?q=&q=b", null)]
    public void BindAsNone_QueryValueSentTwice_TheFirst(string query, string? expected)
    {
        var arguments = Bind(query, route: "x", header: "x", given: "joined");

        Assert.Equal(expected, arguments[1]);
    }

    private static IList<object?> Bind(
        string query, string route, string header, string? given = null)
    {
        var method = typeof(Handlers).GetMethod(nameof(Handlers.Read))!;
        var parameters = RequestParameters.For(method, new ServiceCollection().BuildServiceProvider(), []);
        var http = new DefaultHttpContext();
        http.Request.QueryString = new QueryString(query);
        http.Request.RouteValues["id"] = route;
        http.Request.Headers["X-Name"] = header;
        var context = new DefaultEndpointFilterInvocationContext(
            http,
            route,
            given ?? http.Request.Query["q"].ToString(),
            header);

        BlankValues.BindAsNone(context, parameters, acceptsInvalid: false);

        return context.Arguments;
    }

    public static class Handlers
    {
#pragma warning disable IDE0060
        public static void Read(
            string id,
            [FromQuery] string q,
            [FromHeader(Name = "X-Name")] string name)
        {
        }
#pragma warning restore IDE0060
    }
}
