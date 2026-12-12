using Bitwarden.Server.Sdk.Resources;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;

namespace Bitwarden.Server.Sdk.Service.Tests.Endpoints;

/// <summary>
/// A service does not start with an endpoint that answers requests but is missing from its
/// OpenAPI document, or whose <c>Map</c> line disagrees with its attribute.
/// </summary>
public sealed class StandardEndpointCheckTests
{
    [Fact]
    public void Build_EndpointInTheDocument_Starts()
    {
        Assert.Null(Record.Exception(() => new Published(hidden: false).Build()));
    }

    [Fact]
    public void Build_EndpointHiddenOnPurpose_RefusesNamingIt()
    {
        var actual = Assert.Throws<InvalidOperationException>(() => new Published(hidden: true).Build());

        Assert.Equal(
            "The service's endpoints do not meet the standards:" + System.Environment.NewLine
            + "  - 'PublishedEndpoints.GetWidget' answers requests but is not in the OpenAPI document, and every API a service "
            + "exposes is published.",
            actual.Message);
    }

    [Fact]
    public void Build_MappedWithAnotherVerb_RefusesNamingIt()
    {
        var actual = Assert.Throws<InvalidOperationException>(() => new Published(hidden: false, verb: HttpMethods.Post).Build());

        Assert.Equal(
            "The service's endpoints do not meet the standards:" + System.Environment.NewLine
            + "  - 'PublishedEndpoints.GetWidget' is [StandardReadOne], which is GET, but is mapped with POST.",
            actual.Message);
    }

    // A branch of an application keeps its own endpoints, in a route builder of its own; checking that builder checks
    // the branch's endpoints, and only those. The application and the branch each map a wrong verb, which the check
    // finds itself, and a handler that building its endpoint refuses, which is collected in the one service provider
    // they share. Each check, in either order, names only its own builder's.
    [Fact]
    public void RequireStandards_OnABranchsRouteBuilder_ChecksOnlyTheBranchsEndpoints()
    {
        var app = new Published(hidden: false).Build();
        app.MapGroup("api/v1/gadgets").WithStandards()
            .MapMethods("{id}", [HttpMethods.Put], PublishedEndpoints.GetWidget);
        app.MapGroup("api/v1/my-widgets").WithStandards().MapGet("", PersonalEndpoints.MyWidgets);
        var branch = new ApplicationBuilder(app.Services);
        IEndpointRouteBuilder? endpoints = null;
        branch.UseRouting();
        branch.UseEndpoints(builder =>
        {
            builder.MapGroup("api/v1/widgets").WithStandards()
                .MapMethods("{id}", [HttpMethods.Post], PublishedEndpoints.GetWidget);
            builder.MapGroup("api/v1/their-widgets").WithStandards().MapGet("", PersonalEndpoints.TheirWidgets);
            endpoints = builder;
        });

        var appFirst = Assert.Throws<InvalidOperationException>(() => app.RequireStandards());
        var branchFailure = Assert.Throws<InvalidOperationException>(() => endpoints!.RequireStandards());
        var appAgain = Assert.Throws<InvalidOperationException>(() => app.RequireStandards());

        var appExpected = "The service's endpoints do not meet the standards:" + System.Environment.NewLine
            + "  - 'PersonalEndpoints.MyWidgets' takes the Person, so it must require one: declare User = "
            + "ContextRequirement.Required on it or its class." + System.Environment.NewLine
            + "  - 'PublishedEndpoints.GetWidget' is [StandardReadOne], which is GET, but is mapped with PUT.";
        Assert.Equal(appExpected, appFirst.Message);
        Assert.Equal(appExpected, appAgain.Message);
        Assert.Equal(
            "The service's endpoints do not meet the standards:" + System.Environment.NewLine
            + "  - 'PersonalEndpoints.TheirWidgets' takes the Person, so it must require one: declare User = "
            + "ContextRequirement.Required on it or its class." + System.Environment.NewLine
            + "  - 'PublishedEndpoints.GetWidget' is [StandardReadOne], which is GET, but is mapped with POST.",
            branchFailure.Message);
    }

    // A route group's own builder reads its endpoints without the group's conventions, WithStandards among them, so a
    // check there would see none of what they refuse and let the service start. It is refused instead.
    [Fact]
    public void RequireStandards_OnARouteGroup_Refuses()
    {
        var app = new Published(hidden: false).Build();
        var group = app.MapGroup("api/v1/my-widgets").WithStandards();
        group.MapGet("", PersonalEndpoints.MyWidgets);

        var refused = Assert.Throws<InvalidOperationException>(() => group.RequireStandards());

        Assert.Equal(
            "RequireStandards was called on a route group, whose endpoints it would read without the group's conventions. "
            + "Call it on the application, or on a branch's endpoint route builder.",
            refused.Message);
    }

    // Only a standard search or bulk operation has its expression checked against the resource's
    // filterable fields; anywhere else the expression would reach the entity unchecked.
    [Theory]
    [InlineData(nameof(FilteredEndpoints.FindWidgets), "Search")]
    [InlineData(nameof(FilteredEndpoints.TidyWidgets), "BulkDelete")]
    [InlineData(nameof(FilteredEndpoints.MatchWidgets), "Query")]
    public void Build_FilterOutsideAStandardSearchOrBulkOperation_RefusesNamingIt(string handler, string type)
    {
        var actual = Assert.Throws<InvalidOperationException>(() => new Filtered(handler).Build());

        Assert.Equal(
            "The service's endpoints do not meet the standards:" + System.Environment.NewLine
            + $"  - 'FilteredEndpoints.{handler}' takes 'request' as a {type}, whose filter would reach it without being "
            + "checked against the fields the resource marks filterable. Take a Search<T> on a [StandardSearch] operation, "
            + "or a bulk request on the [StandardBulk...] operation it belongs to, in a group mapped WithStandards().",
            actual.Message);
    }

    [Fact]
    public void Build_FilterOnAStandardSearch_IsNotRefusedForIt()
    {
        var actual = Record.Exception(() => new Filtered(nameof(FilteredEndpoints.SearchWidgets)).Build());

        Assert.DoesNotContain("takes 'request' as a", actual?.Message ?? string.Empty, StringComparison.Ordinal);
    }

    private sealed class Filtered(string handler)
        : Service("filtered-probe", "Filtered Probe", [])
    {
        // Its operations declare no scope of their own, so the service's defaults name them.
        protected override global::Bitwarden.Server.Sdk.Authorization.AuthorizationDefaults Authorization =>
            new() { ReadScope = "probes.read", WriteScope = "probes.write" };

        protected override WebApplicationBuilder CreateBuilder()
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
            builder.WebHost.UseTestServer();
            return builder;
        }

        protected override void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
            var widgets = endpoints.MapGroup("api/v1/widgets").WithStandards();

            _ = handler switch
            {
                nameof(FilteredEndpoints.FindWidgets) => widgets.MapPost("{id}/actions/find-widgets", FilteredEndpoints.FindWidgets),
                nameof(FilteredEndpoints.TidyWidgets) => widgets.MapPost("{id}/actions/tidy-widgets", FilteredEndpoints.TidyWidgets),
                nameof(FilteredEndpoints.MatchWidgets) => endpoints.MapGroup("api/v1").WithStandards()
                    .MapPost("widgets:search", FilteredEndpoints.MatchWidgets),
                _ => widgets.MapPost(":search", FilteredEndpoints.SearchWidgets),
            };
        }
    }

    private sealed class Published(bool hidden, string verb = "GET")
        : Service("published-probe", "Published Probe", [])
    {
        // Its operations declare no scope of their own, so the service's defaults name them.
        protected override global::Bitwarden.Server.Sdk.Authorization.AuthorizationDefaults Authorization =>
            new() { ReadScope = "probes.read", WriteScope = "probes.write" };

        protected override WebApplicationBuilder CreateBuilder()
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
            builder.WebHost.UseTestServer();
            return builder;
        }

        protected override void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
            var widget = endpoints.MapGroup("api/v1/widgets").WithStandards()
                .MapMethods("{id}", [verb], PublishedEndpoints.GetWidget);

            if (hidden)
            {
                widget.ExcludeFromDescription();
            }
        }
    }
}

/// <summary>
/// What <see cref="StandardEndpointCheckTests"/> publishes.
/// </summary>
public sealed record Widget : Resource;
