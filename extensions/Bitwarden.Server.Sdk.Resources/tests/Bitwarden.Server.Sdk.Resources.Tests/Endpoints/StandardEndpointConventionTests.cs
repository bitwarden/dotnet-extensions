using System.Reflection;
using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardEndpointConventionTests
{
    private static readonly AuthorizationDefaults Scoped = new() { ReadScope = "widgets.read", WriteScope = "widgets.write" };

    [Fact]
    public async Task Apply_RequestDelegate_NeverRuns()
    {
        var ran = false;
        var endpoint = WithoutHandler(() => ran = true, Services());

        StandardEndpointConvention.Apply(endpoint);

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.RequestDelegate!(new DefaultHttpContext()));
        Assert.Equal(StandardEndpointConvention.WithoutHandler("api/v1/export"), actual.Message);
        Assert.False(ran);
    }

    [Fact]
    public void Apply_RequestDelegateAndNowhereToReportIt_Throws()
    {
        var endpoint = WithoutHandler(() => { }, new ServiceCollection().BuildServiceProvider());

        var actual = Assert.Throws<InvalidOperationException>(() => StandardEndpointConvention.Apply(endpoint));

        Assert.Equal(StandardEndpointConvention.WithoutHandler("api/v1/export"), actual.Message);
    }

    [Fact]
    public async Task Apply_RefusedDeclaration_TheHandlerNeverRuns()
    {
        var endpoint = Endpoint(nameof(Handlers.Mine));

        StandardEndpointConvention.Apply(endpoint);

        await Assert.ThrowsAsync<InvalidOperationException>(() => endpoint.RequestDelegate!(new DefaultHttpContext()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Apply_FiltersBesideThePlatforms_CountsOnlyThem(int others)
    {
        var endpoint = Endpoint(nameof(Handlers.CreateWidget));
        endpoint.FilterFactories.Add(StandardEndpointFilter.Create);

        for (var added = 0; added < others; added++)
        {
            endpoint.FilterFactories.Add((_, next) => next);
        }

        StandardEndpointConvention.Apply(endpoint);

        Assert.Equal(others, Assert.Single(endpoint.Metadata.OfType<EndpointFilters>()).Count);
    }

    // The request delegate generator can't resolve the Delegate Runtime(...) returns (RDG002), so the framework's runtime
    // factory builds that endpoint.
#pragma warning disable RDG002
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Apply_HostCallingAddValidation_CountsNoFilters(bool generated)
    {
        var endpoint = BuiltWithValidation(generated
            ? group => group.MapGet("{id}", Handlers.ReadWidget)
            : group => group.MapGet("{id}", Runtime(Handlers.ReadWidget)));

        Assert.Equal(0, Assert.Single(endpoint.Metadata.OfType<EndpointFilters>()).Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Apply_HostCallingAddValidationWithValidationTurnedBackOn_CountsTheValidationFilter(bool generated)
    {
        var endpoint = BuiltWithValidation(generated
            ? group => group.MapGet("{id}", Handlers.ReadWidget).Add(TurnValidationBackOn)
            : group => group.MapGet("{id}", Runtime(Handlers.ReadWidget)).Add(TurnValidationBackOn));

        Assert.Equal(1, Assert.Single(endpoint.Metadata.OfType<EndpointFilters>()).Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Apply_HostCallingAddValidationAndAFilterBeside_CountsTheFilter(bool generated)
    {
        var endpoint = BuiltWithValidation(generated
            ? group => group.MapGet("{id}", Handlers.ReadWidget).AddEndpointFilter((context, next) => next(context))
            : group => group.MapGet("{id}", Runtime(Handlers.ReadWidget)).AddEndpointFilter((context, next) => next(context)));

        Assert.Equal(1, Assert.Single(endpoint.Metadata.OfType<EndpointFilters>()).Count);
    }
#pragma warning restore RDG002

    [Theory]
    [InlineData("api/v1/widgets", "createWidget")]
    [InlineData("api/v2/widgets", "createWidgetV2")]
    public void Apply_StandardOperation_NamedForTheMethodAndVersion(string route, string expected)
    {
        var endpoint = Endpoint(nameof(Handlers.CreateWidget), route);

        StandardEndpointConvention.Apply(endpoint);

        Assert.Equal(expected, Assert.Single(endpoint.Metadata.OfType<IEndpointNameMetadata>()).EndpointName);
    }

    [Fact]
    public void Apply_NamedByHand_TheAuthorsName()
    {
        var endpoint = Endpoint(nameof(Handlers.CreateWidget));
        endpoint.Metadata.Add(new EndpointNameMetadata("makeWidget"));

        StandardEndpointConvention.Apply(endpoint);

        Assert.Equal("makeWidget", Assert.Single(endpoint.Metadata.OfType<IEndpointNameMetadata>()).EndpointName);
    }

    [Fact]
    public void Apply_StandardOperation_DocumentsItsResponseInPlaceOfTheInferredOne()
    {
        var endpoint = Endpoint(nameof(Handlers.CreateWidget));
        endpoint.Metadata.Add(new ProducesResponseTypeMetadata(200, typeof(ResourceDocument<Gadget>), ["application/json"]));

        StandardEndpointConvention.Apply(endpoint);

        var actual = Assert.Single(endpoint.Metadata.OfType<IProducesResponseTypeMetadata>());
        Assert.Equal(201, actual.StatusCode);
        Assert.Equal(typeof(ResourceDocument<Gadget>), actual.Type);
        Assert.Equal(["application/json"], actual.ContentTypes);
    }

    [Fact]
    public void Apply_StandardOperationReturningNothing_DocumentsNoBody()
    {
        var endpoint = Endpoint(nameof(Handlers.DeleteWidget));

        StandardEndpointConvention.Apply(endpoint);

        var actual = Assert.Single(endpoint.Metadata.OfType<IProducesResponseTypeMetadata>());
        Assert.Equal(204, actual.StatusCode);
        Assert.Equal(typeof(void), actual.Type);
    }

    [Fact]
    public void Apply_ResponseDeclaredByHand_TheAuthorsResponse()
    {
        var endpoint = Endpoint(nameof(Handlers.ReadWidget));

        StandardEndpointConvention.Apply(endpoint);

        Assert.Empty(endpoint.Metadata.OfType<ProducesResponseTypeMetadata>());
    }

    [Fact]
    public void Apply_PlainHandlerAnsweringText_DocumentedAsJson()
    {
        var endpoint = Endpoint(nameof(Handlers.Ping));
        endpoint.Metadata.Add(new ProducesResponseTypeMetadata(200, typeof(string), ["text/plain"]));

        StandardEndpointConvention.Apply(endpoint);

        var actual = Assert.Single(endpoint.Metadata.OfType<ProducesResponseTypeMetadata>());
        Assert.Equal(200, actual.StatusCode);
        Assert.Equal(typeof(string), actual.Type);
        Assert.Equal(["application/json"], actual.ContentTypes);
        Assert.Empty(endpoint.Metadata.OfType<IEndpointNameMetadata>());
    }

    [Fact]
    public void Apply_ClassAttributes_FirstWithoutTheCompilersOwn()
    {
        var endpoint = Endpoint(nameof(Handlers.CreateWidget));

        StandardEndpointConvention.Apply(endpoint);

        Assert.IsType<TagsAttribute>(endpoint.Metadata[0]);
        Assert.DoesNotContain(endpoint.Metadata, metadata => metadata.GetType().Namespace == "System.Runtime.CompilerServices");
    }

    // An endpoint with no verb metadata, or an empty list, answers every verb.
    [Theory]
    [InlineData(new[] { "GET" }, "widgets.read")]
    [InlineData(new[] { "POST" }, "widgets.write")]
    [InlineData(new string[0], "widgets.write")]
    [InlineData(null, "widgets.write")]
    public void Apply_PlainHandler_OnlyReadsTakeTheReadScope(string[]? verbs, string scope)
    {
        var endpoint = Endpoint(nameof(Handlers.Ping), services: Services(new AuthorizationDefaults
        {
            ReadScope = "widgets.read",
            WriteScope = "widgets.write",
        }));

        if (verbs is not null)
        {
            endpoint.Metadata.Add(new HttpMethodMetadata(verbs));
        }

        StandardEndpointConvention.Apply(endpoint);

        Assert.Equal(scope, Assert.Single(OperationAuthorization.SettledIn(endpoint.Metadata)).Scope);
    }

    [Fact]
    public void Apply_StandardRead_TakesTheReadScope()
    {
        var endpoint = Endpoint(nameof(Handlers.ListWidgets), services: Services(new AuthorizationDefaults
        {
            ReadScope = "widgets.read",
            WriteScope = "widgets.write",
        }));
        endpoint.Metadata.Add(new HttpMethodMetadata(["POST"]));

        StandardEndpointConvention.Apply(endpoint);

        Assert.Equal("widgets.read", Assert.Single(OperationAuthorization.SettledIn(endpoint.Metadata)).Scope);
    }

    [Fact]
    public void Apply_CurrentUserWithoutRequiringOne_ReportedAsAProblem()
    {
        var problems = new StandardEndpointProblems();

        StandardEndpointConvention.Apply(Endpoint(nameof(Handlers.Mine), services: Services(problems: problems)));

        Assert.Equal(
            ["'Handlers.Mine' takes the CurrentUser, so it must require one: declare User = ContextRequirement.Required on it or its class."],
            problems.Of(new HashSet<MethodInfo> { Method(nameof(Handlers.Mine)) }));
    }

    [Fact]
    public void Apply_CurrentUserWithoutRequiringOneAndNothingCollecting_Thrown()
    {
        var services = new ServiceCollection().AddOptions().AddSingleton(Scoped).BuildServiceProvider();

        var actual = Assert.Throws<InvalidOperationException>(() => StandardEndpointConvention.Apply(Endpoint(nameof(Handlers.Mine), services: services)));

        Assert.Equal("'Handlers.Mine' takes the CurrentUser, so it must require one: declare User = ContextRequirement.Required on it or its class.", actual.Message);
    }

    [Fact]
    public void Apply_PersonRequired_NoProblem()
    {
        var problems = new StandardEndpointProblems();

        StandardEndpointConvention.Apply(Endpoint(nameof(Handlers.Ours), services: Services(problems: problems)));

        Assert.Empty(problems.Of(new HashSet<MethodInfo> { Method(nameof(Handlers.Ours)) }));
    }

    [Fact]
    public void Apply_FormModel_NoAntiforgeryToken()
    {
        var endpoint = Endpoint(nameof(Handlers.Upload));

        StandardEndpointConvention.Apply(endpoint);

        Assert.False(Assert.Single(endpoint.Metadata.OfType<IAntiforgeryMetadata>()).RequiresValidation);
    }

    [Theory]
    [InlineData(typeof(IResult))]
    [InlineData(typeof(Task<IResult>))]
    public void ResponseType_Result_Null(Type returnType)
    {
        Assert.Null(StandardEndpointConvention.ResponseType(returnType));
    }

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

    private static MethodInfo Method(string name) => typeof(Handlers).GetMethod(name)!;

    private static Delegate Runtime(Delegate handler) => handler;

    private static void TurnValidationBackOn(EndpointBuilder endpoint)
    {
        foreach (var disabled in endpoint.Metadata.OfType<IDisableValidationMetadata>().ToList())
        {
            endpoint.Metadata.Remove(disabled);
        }
    }

    private static Endpoint BuiltWithValidation(Action<RouteGroupBuilder> map)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddValidation();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(Scoped);
        var app = builder.Build();
        map(app.MapGroup("api/v1/widgets").WithStandards());

        return Assert.Single(((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints));
    }

    private static RouteEndpointBuilder WithoutHandler(Action run, IServiceProvider services) =>
        new(
            _ =>
            {
                run();
                return Task.CompletedTask;
            },
            RoutePatternFactory.Parse("api/v1/export"),
            0)
        {
            ApplicationServices = services,
        };

    private static RouteEndpointBuilder Endpoint(string handler, string route = "api/v1/widgets", IServiceProvider? services = null)
    {
        var endpoint = new RouteEndpointBuilder(_ => Task.CompletedTask, RoutePatternFactory.Parse(route), 0)
        {
            ApplicationServices = services ?? Services(),
        };
        endpoint.Metadata.Add(Method(handler));

        return endpoint;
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

    private static ServiceProvider Services(AuthorizationDefaults? defaults = null, StandardEndpointProblems? problems = null)
    {
        var services = new ServiceCollection().AddOptions();
        services.AddSingleton(problems ?? new StandardEndpointProblems());
        services.AddSingleton(defaults ?? Scoped);

        return services.BuildServiceProvider();
    }

    public sealed record Gadget : Resource;

    public sealed class GadgetForm
    {
        public string? Label { get; set; }
    }

    [Tags("Gadgets")]
    public static class Handlers
    {
        [StandardCreate]
        public static Task<ResourceDocument<Gadget>> CreateWidget(ResourceDocument<Gadget> request) => Task.FromResult(request);

        [StandardDelete]
        public static Task DeleteWidget(string id) => Task.CompletedTask;

        [StandardReadOne]
        [ProducesResponseType<string>(200)]
        public static string ReadWidget(string id) => id;

        [StandardSearch("api/v1/widgets")]
        public static string ListWidgets() => string.Empty;

        public static string Ping() => "pong";

        [StandardReadMany]
        public static string Mine(CurrentUser user) => user.Id.ToString();

        [StandardReadMany]
        [Authorization(User = ContextRequirement.Required)]
        public static string Ours(CurrentUser user) => user.Id.ToString();

        [StandardCreate]
        public static string Upload([FromForm] GadgetForm form) => form.Label ?? string.Empty;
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
