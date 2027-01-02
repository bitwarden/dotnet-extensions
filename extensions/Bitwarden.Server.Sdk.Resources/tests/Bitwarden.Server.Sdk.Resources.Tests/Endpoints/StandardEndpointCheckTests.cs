using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardEndpointCheckTests
{
    private const string Heading = "The service's endpoints do not meet the standards:";

    [Fact]
    public void RequireStandards_EndpointsThatMeetThem_Starts()
    {
        var app = App();
        var widgets = app.MapGroup("api/v1/widgets").WithStandards();
        widgets.MapGet("{id:guid}", Handlers.ReadWidget);
        widgets.MapPost("", Handlers.CreateWidget);
        app.MapGet("health", () => "ok");

        app.RequireStandards();
    }

    [Fact]
    public void RequireStandards_RouteGroup_Refused()
    {
        var group = App().MapGroup("api/v1");

        var actual = Assert.Throws<InvalidOperationException>(() => group.RequireStandards());

        Assert.Equal(
            "RequireStandards was called on a route group, whose endpoints it would read without the group's conventions. "
            + "Call it on the application, or on a branch's endpoint route builder.",
            actual.Message);
    }

    [Fact]
    public void RequireStandards_TwoHandlersPublishedUnderOneName_Refused()
    {
        var actual = Refused(app =>
        {
            app.MapGet("api/v1/widgets/{id}", Handlers.ReadWidget).WithStandards();
            app.MapGet("api/v1/gadgets/{id}", OtherHandlers.ReadWidget).WithStandards();
        });

        Assert.Equal(
            ["'Handlers.ReadWidget' at '/api/v1/widgets/{id}' and 'OtherHandlers.ReadWidget' at '/api/v1/gadgets/{id}' would both be "
                + "published as 'readWidget', and an operation identifier must be unique across the service."],
            actual);
    }

    [Fact]
    public void RequireStandards_OneHandlerMappedTwice_Refused()
    {
        var actual = Refused(app =>
        {
            app.MapGet("api/v1/widgets/{id}", Handlers.ReadWidget).WithStandards();
            app.MapGet("api/v1/my-widgets/{id}", Handlers.ReadWidget).WithStandards();
        });

        Assert.Equal(
            ["'Handlers.ReadWidget' at '/api/v1/widgets/{id}' and 'Handlers.ReadWidget' at '/api/v1/my-widgets/{id}' would both be "
                + "published as 'readWidget', and an operation identifier must be unique across the service."],
            actual);
    }

    [Fact]
    public void RequireStandards_SecondNameOnAnEndpointLeftOutOfTheDocument_Allowed()
    {
        var app = App();
        app.MapGet("api/v1/widgets/{id}", Handlers.ReadWidget).WithStandards();
        app.MapGet("internal/widgets", () => string.Empty).WithName("readWidget").ExcludeFromDescription();

        app.RequireStandards();
    }

    [Fact]
    public void RequireStandards_StandardEndpointLeftOutOfTheDocument_Refused()
    {
        var actual = Refused(app => app.MapGet("api/v1/widgets/{id}", Handlers.ReadWidget).WithStandards().ExcludeFromDescription());

        Assert.Equal(
            ["'Handlers.ReadWidget' answers requests but is not in the OpenAPI document, and every API a service exposes is published."],
            actual);
    }

    [Fact]
    public void RequireStandards_AnotherVerbThanTheAttributes_Refused()
    {
        var actual = Refused(app => app.MapPut("api/v1/widgets/{id}", Handlers.ReadWidget).WithStandards());

        Assert.Equal(["'Handlers.ReadWidget' is [StandardReadOne], which is GET, but is mapped with PUT."], actual);
    }

    [Fact]
    public void RequireStandards_EveryVerb_Refused()
    {
        var actual = Refused(app => app.Map("api/v1/widgets/{id}", Handlers.ReadWidget).WithStandards());

        Assert.Equal(["'Handlers.ReadWidget' is [StandardReadOne], which is GET, but is mapped with every verb."], actual);
    }

    [Fact]
    public void RequireStandards_AnotherRouteThanTheAttributes_Refused()
    {
        var actual = Refused(app => app.MapGet("api/v1/widgets/{id}/label", Handlers.ReadWidget).WithStandards());

        Assert.Equal(
            ["'Handlers.ReadWidget' is [StandardReadOne] at '{id}', but is mapped at '/api/v1/widgets/{id}/label'."],
            actual);
    }

    [Fact]
    public void RequireStandards_FilterOnAnEndpointWithoutTheStandards_Refused()
    {
        var actual = Refused(app => app.MapPost("api/v1/widgets/search", Handlers.SearchWidgets));

        Assert.Equal([Unchecked("Handlers.SearchWidgets", "request", "Search")], actual);
    }

    [Fact]
    public void RequireStandards_HandlerMappedAsARequestDelegate_Refused()
    {
        var actual = Refused(app =>
        {
            app.MapGet("api/v1/export", Handlers.Export).WithStandards();
            app.MapGet("health", Handlers.Export);
        });

        Assert.Equal(
            ["'/api/v1/export' is mapped with a RequestDelegate, so the authorization and other attributes on its handler cannot be "
                + "read. C# makes one of a handler that takes only an HttpContext: cast that handler to Delegate where it is mapped. Map "
                + "an endpoint the framework provides, such as a health check, outside the group mapped WithStandards()."],
            actual);
    }

    [Theory]
    [InlineData(nameof(Handlers.TakesModelWithDelete), "BulkDelete")]
    [InlineData(nameof(Handlers.TakesModelWithCreate), "BulkCreate")]
    [InlineData(nameof(Handlers.TakesModelWithQuery), "Query")]
    public void Unchecked_BulkRequestOrQueryInsideAModel_Refused(string handler, string type)
    {
        var problems = new List<string>();

        StandardEndpointCheck.Unchecked(typeof(Handlers).GetMethod(handler)!, standardized: true, problems);

        Assert.Equal(
            [$"'Handlers.{handler}' takes 'model' with a {type} inside it, which would reach it without being checked. "
                + "Take it as a parameter of its own."],
            problems);
    }

    [Fact]
    public void Unchecked_QueryInsideAModelThatNoCallerCanSet_Allowed()
    {
        var problems = new List<string>();

        StandardEndpointCheck.Unchecked(typeof(Handlers).GetMethod(nameof(Handlers.TakesModelWithComputedQuery))!, standardized: true, problems);

        Assert.Empty(problems);
    }

    [Fact]
    public void RequireStandards_HostLimitsOnEndpointsWithoutTheStandards_Refused()
    {
        var actual = Refused(app =>
        {
            app.MapGet("self", Handlers.SelfHosted);
            app.MapGet("cloud", CloudHandlers.Read);
            app.MapGet("self/export", Handlers.SelfHostedExport);
            app.MapGet("cloud/export", Handlers.CloudExport);
        });

        Assert.Equal([HostLimited("Handlers.SelfHosted"), HostLimited("CloudHandlers.Read"), HostLimited("self/export"), HostLimited("cloud/export")], actual);
    }

    [Fact]
    public void RequireStandards_ProblemsOfAnotherRouteBuilder_NotRepeated()
    {
        var app = App();
        app.Services.GetRequiredService<StandardEndpointProblems>()
            .Add(typeof(OtherHandlers).GetMethod(nameof(OtherHandlers.ReadWidget))!, "another builder's");
        app.MapGet("api/v1/widgets/{id}", Handlers.ReadWidget).WithStandards();

        app.RequireStandards();
    }

    [Fact]
    public void RequireStandards_SeveralProblems_AllNamedWithTheServicesOwn()
    {
        var actual = Refused(
            app =>
            {
                app.MapPut("api/v1/widgets/{id}", Handlers.ReadWidget).WithStandards();
                app.Services.GetRequiredService<StandardEndpointProblems>()
                    .Add(typeof(Handlers).GetMethod(nameof(Handlers.ReadWidget))!, "found while it was built");
            },
            services => services.AddSingleton<IStandardEndpointCheck, CountsEndpoints>());

        Assert.Equal(
            [
                "found while it was built",
                "'Handlers.ReadWidget' is [StandardReadOne], which is GET, but is mapped with PUT.",
                "1 endpoint",
            ],
            actual);
    }

    [Theory]
    [InlineData("api/v1/widgets/{id:guid}", "{id}", true)]
    [InlineData("api/v1/widgets/{id}", "{id:guid}", true)]
    [InlineData("api/v1/files/{**path}", "{**path}", true)]
    [InlineData("api/v1/files/{**path}", "{path}", false)]
    [InlineData("api/v1/widgets/{id}", "{number}", false)]
    [InlineData("api/v1/my-widgets", "widgets", false)]
    [InlineData("widgets", "widgets", true)]
    [InlineData("api/v1/widgets", "", true)]
    [InlineData("api/v1/widgets", null, true)]
    [InlineData("/api/v1/widgets/", "~/api/v1/widgets", true)]
    [InlineData("api/v1/widgets", "/api/v1/widgets", true)]
    [InlineData("api/v1/widgets", "/widgets", false)]
    public void Matches_RouteAndTemplate_WhetherTheRouteEndsWithIt(string route, string? template, bool expected)
    {
        Assert.Equal(expected, StandardEndpointCheck.Matches(route, template));
    }

    [Theory]
    [InlineData(nameof(Handlers.SearchWidgets), true, null)]
    [InlineData(nameof(Handlers.SearchWidgets), false, "Search")]
    [InlineData(nameof(Handlers.TakesUpdate), true, "BulkUpdate")]
    [InlineData(nameof(Handlers.TakesDelete), true, "BulkDelete")]
    [InlineData(nameof(Handlers.TakesAction), true, "BulkAction")]
    [InlineData(nameof(Handlers.TakesActionWithData), true, "BulkAction")]
    [InlineData(nameof(Handlers.TakesQuery), true, "Query")]
    [InlineData(nameof(Handlers.TakesCreate), true, null)]
    public void Unchecked_Handler_RefusedWhereItsFilterIsNotChecked(string handler, bool standardized, string? type)
    {
        var problems = new List<string>();

        StandardEndpointCheck.Unchecked(typeof(Handlers).GetMethod(handler)!, standardized, problems);

        Assert.Equal(type is null ? [] : [Unchecked($"Handlers.{handler}", "request", type)], problems);
    }

    private static string HostLimited(string handler) =>
        $"'{handler}' is limited to some hosts by [SelfHostedOnly] or [NotSelfHostedOnly], which has no effect on an endpoint "
        + "mapped without WithStandards().";

    private static string Unchecked(string handler, string parameter, string type) =>
        $"'{handler}' takes '{parameter}' as a {type}, whose filter would reach it without being checked against the fields the "
        + "resource marks filterable. Take a Search<T> on a [StandardSearch] operation, or a bulk request on the "
        + "[StandardBulk...] operation it belongs to, in a group mapped WithStandards().";

    private static string[] Refused(Action<WebApplication> map, Action<IServiceCollection>? configure = null)
    {
        var app = App(configure);
        map(app);

        var lines = Assert.Throws<InvalidOperationException>(() => app.RequireStandards()).Message.Split(System.Environment.NewLine);

        Assert.Equal(Heading, lines[0]);

        return [.. lines.Skip(1).Select(line =>
        {
            Assert.StartsWith("  - ", line);
            return line[4..];
        })];
    }

    private static WebApplication App(Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddStandardEndpoints();
        builder.Services.AddSingleton(new AuthorizationDefaults { ReadScope = "widgets.read", WriteScope = "widgets.write" });
        configure?.Invoke(builder.Services);

        return builder.Build();
    }

    public sealed record Widget : Resource;

    public sealed record WithDelete(string Id, BulkDelete<Widget> Body);

    public sealed class WithCreate(BulkCreate<Widget> body)
    {
        public int Count { get; } = body.Data.Count;
    }

    public sealed class WithQuery
    {
        public Query? Filter { get; set; }
    }

    public sealed class WithComputedQuery
    {
        public string? Text { get; set; }

        public Query? Computed => null;

        public Query? Loaded { get; private set; }
    }

    private sealed class CountsEndpoints : IStandardEndpointCheck
    {
        public void Check(IReadOnlyList<Endpoint> endpoints, ICollection<string> problems) => problems.Add($"{endpoints.Count} endpoint");
    }

    public static class OtherHandlers
    {
        [StandardReadOne]
        public static string ReadWidget(string id) => id;
    }

    [NotSelfHostedOnly]
    public static class CloudHandlers
    {
        public static string Read() => string.Empty;
    }

    public static class Handlers
    {
        [SelfHostedOnly]
        public static string SelfHosted() => string.Empty;

        [SelfHostedOnly]
        public static Task SelfHostedExport(HttpContext http) => Task.CompletedTask;

        [NotSelfHostedOnly]
        public static Task CloudExport(HttpContext http) => Task.CompletedTask;

        [StandardReadOne]
        public static string ReadWidget(string id) => id;

        [StandardCreate]
        public static string CreateWidget() => string.Empty;

        public static Task Export(HttpContext http) => Task.CompletedTask;

        [StandardBulkDelete("api/v1/widgets")]
        public static string TakesModelWithDelete([AsParameters] WithDelete model) => string.Empty;

        public static string TakesModelWithCreate([AsParameters] WithCreate model) => string.Empty;

        public static string TakesModelWithComputedQuery([AsParameters] WithComputedQuery model) => string.Empty;

        public static string TakesModelWithQuery([AsParameters] WithQuery model) => string.Empty;

        [StandardSearch("api/v1/widgets")]
        public static string SearchWidgets(Search<Widget> request) => string.Empty;

        public static string TakesUpdate(BulkUpdate<Widget> request) => string.Empty;

        public static string TakesDelete(BulkDelete<Widget> request) => string.Empty;

        public static string TakesAction(BulkAction<Widget> request) => string.Empty;

        public static string TakesActionWithData(BulkAction<Widget, string> request) => string.Empty;

        public static string TakesQuery(Query request) => string.Empty;

        public static string TakesCreate(BulkCreate<Widget> request) => string.Empty;
    }
}
