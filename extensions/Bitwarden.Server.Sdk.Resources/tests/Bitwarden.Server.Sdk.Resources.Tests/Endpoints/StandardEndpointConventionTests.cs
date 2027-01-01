using System.Reflection;
using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardEndpointConventionTests
{
    [Fact]
    public void Apply_ClassMarkedAllowAnonymous_Refused()
    {
        var endpoint = EndpointFor(typeof(OpenToAnybody).GetMethod(nameof(OpenToAnybody.Read))!);

        var actual = Assert.Throws<InvalidOperationException>(() => StandardEndpointConvention.Apply(endpoint));

        Assert.Equal(
            "'OpenToAnybody.Read' is in a class marked [AllowAnonymous], which would open every operation in it. "
            + "Declare [Authorization(Anonymous = true)] on each operation that is open to anybody.",
            actual.Message);
    }

    [Fact]
    public void Apply_OperationDeclaredAnonymous_OpensOnlyThatOperation()
    {
        var open = EndpointFor(typeof(OneOpenOperation).GetMethod(nameof(OneOpenOperation.Open))!);
        var scoped = EndpointFor(typeof(OneOpenOperation).GetMethod(nameof(OneOpenOperation.Scoped))!);

        StandardEndpointConvention.Apply(open);
        StandardEndpointConvention.Apply(scoped);

        Assert.Contains(open.Metadata, item => item is IAllowAnonymous);
        Assert.DoesNotContain(scoped.Metadata, item => item is IAllowAnonymous);
    }

    private static RouteEndpointBuilder EndpointFor(MethodInfo method)
    {
        var endpoint = new RouteEndpointBuilder(_ => Task.CompletedTask, RoutePatternFactory.Parse("api/v1/widgets"), 0)
        {
            ApplicationServices = new ServiceCollection().AddOptions().BuildServiceProvider(),
        };
        endpoint.Metadata.Add(method);

        return endpoint;
    }

    [AllowAnonymous]
    [Authorization(Scope = "widgets.read")]
    private static class OpenToAnybody
    {
        public static string Read() => "widgets";
    }

    [Authorization(Scope = "widgets.read")]
    private static class OneOpenOperation
    {
        [Authorization(Anonymous = true)]
        public static string Open() => "widgets";

        public static string Scoped() => "widgets";
    }
}
