using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Environment;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Validation;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardEndpointFilterTests
{
    [Theory]
    [InlineData("", "/api/v1/widgets/abc")]
    [InlineData("/widget-service", "/widget-service/api/v1/widgets/abc")]
    public void Succeeded_Created_LocationIsTheCollectionAndIdBelowThePathBase(string pathBase, string location)
    {
        var http = Created(pathBase);

        Assert.Equal(location, http.Response.Headers.Location.ToString());
    }

    [Fact]
    public void Succeeded_CreatedWithCharactersAUrlCannotHold_LocationEscaped()
    {
        var http = Created("", path: "/api/v1/people of Zürich", id: "a/b c");

        Assert.Equal("/api/v1/people%20of%20Z%C3%BCrich/a%2Fb%20c", http.Response.Headers.Location.ToString());
    }

    [Fact]
    public void Succeeded_HandlerChoseItsStatus_Kept()
    {
        var http = new DefaultHttpContext();
        http.Response.StatusCode = StatusCodes.Status202Accepted;

        StandardEndpointFilter.Succeeded(
            http, new ResourceDocument<Widget> { Data = new Widget { Id = "abc" } }, StatusCodes.Status201Created);

        Assert.Equal(StatusCodes.Status202Accepted, http.Response.StatusCode);
        Assert.False(http.Response.Headers.ContainsKey("Location"));
    }

    [Fact]
    public void Succeeded_DocumentNamingItsLocation_ThatOne()
    {
        var http = new DefaultHttpContext();

        StandardEndpointFilter.Succeeded(
            http, new ResourceDocument<Widget> { Data = new Widget { Id = "abc" }, Location = "/elsewhere" }, StatusCodes.Status201Created);

        Assert.Equal("/elsewhere", http.Response.Headers.Location.ToString());
    }

    [Fact]
    public void Succeeded_LocationTheHandlerSet_Kept()
    {
        var http = new DefaultHttpContext();
        http.Response.Headers.Location = "/set";

        StandardEndpointFilter.Succeeded(
            http, new ResourceDocument<Widget> { Data = new Widget { Id = "abc" } }, StatusCodes.Status201Created);

        Assert.Equal("/set", http.Response.Headers.Location.ToString());
    }

    [Fact]
    public void Succeeded_AResultOfTheHandlers_LeftToSetItsOwnStatus()
    {
        var http = new DefaultHttpContext();
        var result = Results.Accepted();

        Assert.Same(result, StandardEndpointFilter.Succeeded(http, result, StatusCodes.Status201Created));
        Assert.Equal(StatusCodes.Status200OK, http.Response.StatusCode);
    }

    [Fact]
    public void Succeeded_DocumentWithDeferredLinks_ItsLinksBuiltFromTheRequest()
    {
        var http = new DefaultHttpContext();
        http.Request.Path = "/api/v1/widgets";

        Assert.Equal("/api/v1/widgets", StandardEndpointFilter.Succeeded(http, new PathAsLinks(), StatusCodes.Status200OK));
    }

    [Theory]
    [InlineData(nameof(Handlers.Anywhere))]
    [InlineData(nameof(Handlers.Standard))]
    public async Task Create_HandlerReturningNothing_NoContent(string handler)
    {
        var result = await Run(handler, _ => null);

        Assert.IsType<NoContent>(result);
    }

    [Theory]
    [InlineData(nameof(Handlers.Anywhere))]
    [InlineData(nameof(Handlers.Standard))]
    public async Task Create_HandlerSettingAStatusAndReturningNothing_StatusKept(string handler)
    {
        var result = await Run(handler, http =>
        {
            http.Response.StatusCode = StatusCodes.Status202Accepted;
            return null;
        });

        Assert.IsType<EmptyHttpResult>(result);
    }

    [Theory]
    [InlineData(nameof(Handlers.Anywhere))]
    [InlineData(nameof(Handlers.Standard))]
    public async Task Create_HandlerThatWroteItsResponse_LeftAlone(string handler)
    {
        var result = await Run(handler, http =>
        {
            http.Features.Set<IHttpResponseFeature>(new Started());
            return null;
        });

        Assert.IsType<EmptyHttpResult>(result);
    }

    [Fact]
    public async Task Create_HandlerReturningAString_WrittenAsJson()
    {
        var result = await Run(nameof(Handlers.Anywhere), _ => "text");

        Assert.Equal("text", Assert.IsType<JsonHttpResult<string>>(result).Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_AcceptsInvalidRequestsValueThatDoesNotBind_BadRequest(bool generated)
    {
        var (status, _, ran) = await Send(generated, "api/v1/lenient/abc", "count=many", string.Empty);

        Assert.False(ran);
        Assert.Equal(400, status);
    }

    [Fact]
    public async Task Create_BindingFailedWithNothingToName_BadRequestAndTheHandlerNeverRuns()
    {
        var ran = false;
        var http = new DefaultHttpContext();
        http.Response.StatusCode = StatusCodes.Status400BadRequest;

        var result = await Run(
            nameof(Handlers.Anywhere),
            _ =>
            {
                ran = true;
                return null;
            },
            http: http);

        Assert.False(ran);
        Assert.Equal(400, Assert.IsType<StatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task Create_ExtensionFilters_TheProvidersThenTheClassesThenTheHandlers()
    {
        var order = new List<string>();
        var http = new DefaultHttpContext();
        http.Items[typeof(NotesFilterAttribute)] = order;

        await Run(
            nameof(FilteredHandlers.Filtered),
            _ =>
            {
                order.Add("handler");
                return null;
            },
            services => services.AddSingleton<IStandardEndpointFilterProvider>(new Provides(new NotesFilterAttribute("provider"))),
            http);

        Assert.Equal(["provider", "class", "method", "handler"], order);
    }

    [Fact]
    public void Create_ProblemAndNowhereToReportIt_Throws()
    {
        var actual = Assert.Throws<InvalidOperationException>(() => Filter(
            nameof(Handlers.Anywhere),
            _ => null,
            services => services.AddSingleton<IStandardEndpointFilterProvider>(new Provides(null, "a problem"))));

        Assert.Equal("a problem", actual.Message);
    }

    [Fact]
    public async Task Create_ProblemWhereProblemsAreCollected_ReportedAndTheHandlerNeverRuns()
    {
        var problems = new StandardEndpointProblems();
        var ran = false;

        var filter = Filter(
            nameof(Handlers.Anywhere),
            _ => ran = true,
            services => services
                .AddSingleton(problems)
                .AddSingleton<IStandardEndpointFilterProvider>(new Provides(null, "a problem")));

        Assert.Equal(["a problem"], problems.Of(new HashSet<MethodInfo> { typeof(Handlers).GetMethod(nameof(Handlers.Anywhere))! }));
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await filter(new DefaultEndpointFilterInvocationContext(new DefaultHttpContext())));
        Assert.Equal("a problem", refused.Message);
        Assert.False(ran);
    }

    [Theory]
    [InlineData(nameof(Handlers.NamesOrganization), true, false)]
    [InlineData(nameof(Handlers.NamesProvider), false, true)]
    [InlineData(nameof(Handlers.TakesOwned), false, false)]
    public async Task Create_BodyNamingItsOwner_NotedForTheOwnersTheHandlerDeclares(string handler, bool organization, bool provider)
    {
        var owned = new Owned(Guid.NewGuid(), Guid.NewGuid());
        var expected = new DefaultHttpContext();
        if (organization)
        {
            RequestNamedOwners.NoteOrganization(expected, owned.OrganizationId);
        }

        if (provider)
        {
            RequestNamedOwners.NoteProvider(expected, owned.ProviderId);
        }

        var actual = new DefaultHttpContext();
        await Run(handler, _ => null, http: actual, argument: owned);

        Assert.Equal(expected.Items, actual.Items);
    }

    [Fact]
    public async Task Create_BodyThatCouldNotBeRead_AnsweredWithWhatWasWrongWithIt()
    {
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddOptions().BuildServiceProvider(),
        };
        http.Response.Body = new MemoryStream();
        http.Items[ResourceDocumentReading.FailureKey] = new DocumentFailure(
            StatusCodes.Status422UnprocessableEntity, [new Error { Detail = "The document has no data." }]);
        var ran = false;

        var result = await Run(nameof(Handlers.TakesOwned), _ => ran = true, http: http);
        await Assert.IsAssignableFrom<IResult>(result).ExecuteAsync(http);

        Assert.False(ran);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, http.Response.StatusCode);
        Assert.Contains("The document has no data.", Encoding.UTF8.GetString(((MemoryStream)http.Response.Body).ToArray()), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Create_FormModel_FilledFromItsFormNames(bool bound)
    {
        var http = new DefaultHttpContext();
        http.Request.ContentType = "application/x-www-form-urlencoded";
        http.Request.Form = new FormCollection(new() { ["n"] = "7" });
        var context = new DefaultEndpointFilterInvocationContext(http, [bound ? new UploadForm(0) : null]);

        await Filter(nameof(Handlers.TakesForm), _ => null)(context);

        Assert.Equal(new UploadForm(7), context.Arguments[0]);
    }

    [Theory]
    [InlineData(nameof(Handlers.SelfHostedOnly))]
    [InlineData(nameof(SelfHostedHandlers.SelfHostedByItsClass))]
    public async Task Create_SelfHostedOnlyOffSelfHosted_Refused(string handler)
    {
        var refused = await Assert.ThrowsAsync<InvalidRequestException>(() => Invoke(handler, selfHosted: false));

        Assert.Equal("Only allowed when self hosted.", refused.Message);
    }

    [Theory]
    [InlineData(nameof(Handlers.NotSelfHostedOnly))]
    [InlineData(nameof(CloudHandlers.NotSelfHostedByItsClass))]
    public async Task Create_NotSelfHostedOnlyOnSelfHosted_Refused(string handler)
    {
        var refused = await Assert.ThrowsAsync<InvalidRequestException>(() => Invoke(handler, selfHosted: true));

        Assert.Equal("Only allowed when not self hosted.", refused.Message);
    }

    [Theory]
    [InlineData(nameof(Handlers.SelfHostedOnly), true)]
    [InlineData(nameof(Handlers.NotSelfHostedOnly), false)]
    [InlineData(nameof(Handlers.Anywhere), true)]
    [InlineData(nameof(Handlers.Anywhere), false)]
    public async Task Create_OperationTheHostAllows_HandlerRuns(string handler, bool selfHosted)
    {
        Assert.True(await Invoke(handler, selfHosted));
    }

    public static TheoryData<bool, string, string, string, string, string, bool> Broken() => Cases(
    [
        ("abcd/5/ab", "owner=me", "X-Owner:me", "id", "The field id must be a string with a maximum length of 3.", false),
        ("abc/500/ab", "owner=me", "X-Owner:me", "number", "The field number must be between 1 and 100.", false),
        ("abc/5/AB", "owner=me", "X-Owner:me", "slug", "The field slug must match the regular expression '^[a-z]+$'.", false),
        ("abc/5/ab", "owner=me&count=0", "X-Owner:me", "count", "The field count must be between 1 and 100.", true),
        ("abc/5/ab", "owner=me&label=far-too-long", "X-Owner:me", "label", "The field label must be a string with a maximum length of 5.", true),
        ("abc/5/ab", "owner=me&tag=AB", "X-Owner:me", "tag", "The field tagged must match the regular expression '^[a-z]+$'.", true),
        ("abc/5/ab", "", "X-Owner:me", "owner", "The owner field is required.", true),
        ("abc/5/ab", "owner=", "X-Owner:me", "owner", "The owner field is required.", true),
        ("abc/5/ab", "owner=me", "X-Owner:me|X-Count:0", "X-Count", "The field shelfCount must be between 1 and 9.", false),
        ("abc/5/ab", "owner=me", "X-Owner:me|X-Name:far-too-long", "X-Name", "The field shelfName must be a string with a maximum length of 5.", false),
        ("abc/5/ab", "owner=me", "X-Owner:me|X-Tag:AB", "X-Tag", "The field shelfTag must match the regular expression '^[a-z]+$'.", false),
        ("abc/5/ab", "owner=me", "", "X-Owner", "The shelfOwner field is required.", false),
        ("abc/5/ab", "owner=me&size=0", "X-Owner:me", "size", "The field Page size must be between 1 and 10.", true),
        ("abc/5/ab", "owner=me&tags=a", "X-Owner:me", "tags", "The field tags must be a string or array type with a minimum length of '2'.", true),
    ]);

    [Theory]
    [MemberData(nameof(Broken))]
    public async Task Create_ParameterBreakingItsRule_RefusedNamingTheValue(
        bool generated, string route, string query, string headers, string key, string message, bool queryParameter)
    {
        var (status, errors, ran) = await Send(generated, $"api/v1/rules/{route}", query, headers);

        Assert.False(ran);
        Assert.Equal(422, status);
        var error = Assert.Single(errors);
        Assert.Equal("422", error.Status);
        Assert.Equal(ErrorCodes.InvalidValue, error.Code);
        Assert.Equal(ErrorTitles.InvalidValue, error.Title);
        Assert.Equal(message, error.Detail);
        Assert.Equal(queryParameter ? key : null, error.Parameter);
        Assert.Equal(queryParameter ? null : RequestPointer.For(key), error.Pointer);
    }

    public static TheoryData<bool, string, string, string> Kept() => Cases(
    [
        ("abc/5/ab", "owner=me", "X-Owner:me"),
        ("abc/100/z", "owner=me&count=100&label=short&tag=ab&size=10&tags=a&tags=b", "X-Owner:me|X-Count:9|X-Name:short|X-Tag:ab"),
        ("ab/1/a", "owner=me&label=&tag=", "X-Owner:me"),
        ("ab/1/a", "owner=me&tag=%20", "X-Owner:me|X-Tag: "),
    ]);

    [Theory]
    [MemberData(nameof(Kept))]
    public async Task Create_ParametersKeepingTheirRules_HandlerRuns(bool generated, string route, string query, string headers)
    {
        var (status, _, ran) = await Send(generated, $"api/v1/rules/{route}", query, headers);

        Assert.True(ran);
        Assert.Equal(200, status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_SeveralParametersBreakingRules_AllRefusedTogether(bool generated)
    {
        var (_, errors, _) = await Send(generated, "api/v1/rules/abcd/0/ab", "owner=me&count=0", "X-Owner:me");

        Assert.Equal(
            ["The field id must be a string with a maximum length of 3.", "The field count must be between 1 and 100.", "The field number must be between 1 and 100."],
            errors.Select(error => error.Detail));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_ParameterThatDoesNotBind_RefusedOnlyForThat(bool generated)
    {
        var (_, errors, _) = await Send(generated, "api/v1/rules/abc/many/ab", "owner=me", "X-Owner:me");

        Assert.Equal(["The value 'many' is not valid."], errors.Select(error => error.Detail));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_BodyParameterBreakingItsRule_RefusedPointingAtTheBody(bool generated)
    {
        var (status, errors, ran) = await Send(generated, "api/v1/rules", string.Empty, string.Empty, """[{"text":"a"},{"text":"b"},{"text":"c"}]""");

        Assert.False(ran);
        Assert.Equal(422, status);
        var error = Assert.Single(errors);
        Assert.Equal("The field notes must be a string or array type with a maximum length of '2'.", error.Detail);
        Assert.Equal(RequestPointer.For(string.Empty), error.Pointer);
    }

    [Theory]
    [ClassData(typeof(BulkActionsWithInvalidData))]
    public async Task Create_BulkActionDataBreakingARule_RefusedPointingAtTheMemberSent(bool generated, string body, string pointer)
    {
        var (status, errors, ran) = await Send(generated, "api/v1/rules/bulk-action", string.Empty, string.Empty, body);

        Assert.False(ran);
        Assert.Equal(422, status);
        var error = Assert.Single(errors);
        Assert.Equal("The Text field is required.", error.Detail);
        Assert.Equal(pointer, error.Pointer);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_BodyWhoseMembersFail_ParameterRuleNotRun(bool generated)
    {
        var (_, errors, _) = await Send(generated, "api/v1/rules", string.Empty, string.Empty, """[{"text":"a"},{"text":"b"},{}]""");

        Assert.Equal(["The Text field is required."], errors.Select(error => error.Detail));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_UnreadableBodyAndAParameterBreakingItsRule_RefusedTogether(bool generated)
    {
        var (status, errors, ran) = await Send(generated, "api/v1/rules", "limit=9", string.Empty, "[");

        Assert.False(ran);
        Assert.Equal(422, status);
        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, error => error.Detail == "The field limit must be between 1 and 5." && error.Parameter == "limit");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_BadValueAndAnInvalidModel_BothRefused(bool generated)
    {
        var (status, errors, ran) = await Send(generated, "api/v1/rules/counted-model", "count=many", string.Empty);

        Assert.False(ran);
        Assert.Equal(422, status);
        Assert.Equal(["The query is refused.", "The value 'many' is not valid."], errors.Select(error => error.Detail).Order());
    }

    [Theory]
    [ClassData(typeof(RulesOnOtherKindsOfParameter))]
    public async Task Create_RuleOnAnotherKindOfParameter_Refused(bool generated, string path, string? body, string message)
    {
        var (status, errors, ran) = await Send(generated, path, string.Empty, string.Empty, body);

        Assert.False(ran);
        Assert.Equal(422, status);
        var error = Assert.Single(errors);
        Assert.Equal(message, error.Detail);
        Assert.Equal(RequestPointer.For(string.Empty), error.Pointer);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_BodyKeepingItsRule_HandlerRuns(bool generated)
    {
        var (status, _, ran) = await Send(generated, "api/v1/rules", string.Empty, string.Empty, """[{"text":"a"}]""");

        Assert.True(ran);
        Assert.Equal(200, status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_AcceptsInvalidRequests_ParameterBreakingItsRuleReachesTheHandler(bool generated)
    {
        var (status, _, ran) = await Send(generated, "api/v1/lenient/abcd", "count=0", string.Empty);

        Assert.True(ran);
        Assert.Equal(200, status);
    }

    // AddValidation puts the framework's validation filter on every endpoint, where it would refuse first.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_HostCallingAddValidation_RefusedInTheStandardWords(bool generated)
    {
        var (status, errors, ran) = await Send(generated, "api/v1/rules/abcd/5/ab", "owner=me", "X-Owner:me", validation: true);

        Assert.False(ran);
        Assert.Equal(422, status);
        Assert.Equal(["The field id must be a string with a maximum length of 3."], errors.Select(error => error.Detail));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_HostCallingAddValidationAndAcceptsInvalidRequests_HandlerRuns(bool generated)
    {
        var (status, _, ran) = await Send(generated, "api/v1/lenient/abcd", "count=0", string.Empty, validation: true);

        Assert.True(ran);
        Assert.Equal(200, status);
    }

    [Theory]
    [InlineData(true, "", "")]
    [InlineData(false, "", "")]
    [InlineData(true, "%20", " ")]
    [InlineData(false, "%20", " ")]
    public async Task Create_BlankValues_ReachTheHandlerAsNone(bool generated, string query, string header)
    {
        var (status, _, received) = await SendBlanks(
            generated,
            "api/v1/blanks/abc",
            $"required=x&optional={query}&ruled={query}&fallback={query}&many=a&many={query}",
            $"X-Required:x|X-Optional:{header}");

        Assert.Equal(200, status);
        Assert.Null(received!.Optional);
        Assert.Null(received.Ruled);
        Assert.Equal("default", received.Fallback);
        Assert.Equal(new string?[] { "a", null }, received.Many);
        Assert.Null(received.OptionalHeader);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_ValuesNotBlank_ReachTheHandlerAsSent(bool generated)
    {
        var (status, _, received) = await SendBlanks(
            generated, "api/v1/blanks/abc", "required=%20x%20&optional=a%20b&many=a&many=b", "X-Required: y |X-Optional:z");

        Assert.Equal(200, status);
        Assert.Equal("abc", received!.Id);
        Assert.Equal(" x ", received.Required);
        Assert.Equal(" y ", received.RequiredHeader);
        Assert.Equal("a b", received.Optional);
        Assert.Equal("default", received.Fallback);
        Assert.Equal(new string?[] { "a", "b" }, received.Many);
        Assert.Equal("z", received.OptionalHeader);
    }

    public static TheoryData<bool, string, string, string, string, string, bool> BlankRequired() => Cases(
    [
        ("abc", "required=", "X-Required:x", "required", "The required field is required.", true),
        ("abc", "required=%20%20", "X-Required:x", "required", "The required field is required.", true),
        ("abc", "", "X-Required:x", "required", "The required field is required.", true),
        ("abc", "required=x", "X-Required:", "X-Required", "The requiredHeader field is required.", false),
        ("abc", "required=x", "X-Required: ", "X-Required", "The requiredHeader field is required.", false),
        ("abc", "required=x", "", "X-Required", "The requiredHeader field is required.", false),
        (" ", "required=x", "X-Required:x", "id", "The id field is required.", false),
    ]);

    [Theory]
    [MemberData(nameof(BlankRequired))]
    public async Task Create_RequiredValueBlank_RefusedAsRequired(
        bool generated, string id, string query, string headers, string key, string message, bool queryParameter)
    {
        var (status, errors, received) = await SendBlanks(generated, $"api/v1/blanks/{id}", query, headers);

        Assert.Null(received);
        Assert.Equal(422, status);
        var error = Assert.Single(errors);
        Assert.Equal("422", error.Status);
        Assert.Equal(ErrorCodes.InvalidValue, error.Code);
        Assert.Equal(message, error.Detail);
        Assert.Equal(queryParameter ? key : null, error.Parameter);
        Assert.Equal(queryParameter ? null : RequestPointer.For(key), error.Pointer);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_QueryValueSentTwice_TheFirstReachesTheHandler(bool generated)
    {
        var (status, _, received) = await SendBlanks(
            generated, "api/v1/blanks/abc", "required=x&required=y&ruled=abcd&ruled=efgh", "X-Required:x");

        Assert.Equal(200, status);
        Assert.Equal("x", received!.Required);
        Assert.Equal("abcd", received.Ruled);
    }

    [Theory]
    [ClassData(typeof(QueryValuesSentTwice))]
    public async Task Create_QueryValueSentTwice_TheFirstChecked(bool generated, string query, string message)
    {
        var (status, errors, received) = await SendBlanks(generated, "api/v1/blanks/abc", query, "X-Required:x");

        Assert.Null(received);
        Assert.Equal(422, status);
        Assert.Equal([message], errors.Select(error => error.Detail));
    }

    // Whitespace, not an empty value: the request delegate generator can't bind an empty required value.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_AcceptsInvalidRequestsBlank_RequiredAsSentOptionalAsNone(bool generated)
    {
        var (status, _, received) = await SendBlanks(generated, "api/v1/blanks/lenient/ ", "required=%20&optional=%20", string.Empty);

        Assert.Equal(200, status);
        Assert.Equal(" ", received!.Id);
        Assert.Equal(" ", received.Required);
        Assert.Null(received.Optional);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_AcceptsInvalidRequestsSentTwice_TheFirstReachesTheHandler(bool generated)
    {
        var (status, _, received) = await SendBlanks(generated, "api/v1/blanks/lenient/abc", "required=x&required=y&optional=p&optional=q", string.Empty);

        Assert.Equal(200, status);
        Assert.Equal("x", received!.Required);
        Assert.Equal("p", received.Optional);
    }

    private static TheoryData<bool, string, string, string, string, string, bool> Cases(
        (string Route, string Query, string Headers, string Key, string Message, bool QueryParameter)[] cases)
    {
        var data = new TheoryData<bool, string, string, string, string, string, bool>();

        foreach (var generated in new[] { true, false })
        {
            foreach (var (route, query, headers, key, message, queryParameter) in cases)
            {
                data.Add(generated, route, query, headers, key, message, queryParameter);
            }
        }

        return data;
    }

    private static TheoryData<bool, string, string, string> Cases((string Route, string Query, string Headers)[] cases)
    {
        var data = new TheoryData<bool, string, string, string>();

        foreach (var generated in new[] { true, false })
        {
            foreach (var (route, query, headers) in cases)
            {
                data.Add(generated, route, query, headers);
            }
        }

        return data;
    }

    private static async Task<(int Status, List<Failure> Errors, bool Ran)> Send(
        bool generated, string path, string query, string headers, string? body = null, bool validation = false)
    {
        var (status, errors, ran, _) = await SendAndRecord(generated, path, query, headers, body, validation);

        return (status, errors, ran);
    }

    private static async Task<(int Status, List<Failure> Errors, bool Ran, Received.Values? Received)> SendAndRecord(
        bool generated, string path, string query, string headers, string? body = null, bool validation = false)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton<Ran>();
        builder.Services.AddSingleton<Received>();

        builder.Services.AddSingleton(new AuthorizationDefaults { ReadScope = "rules.read", WriteScope = "rules.write" });

        if (validation)
        {
            // Through a method group: the framework's validation generator handles only one AddValidation call in a
            // project, and StandardEndpointConventionTests makes it.
            Func<IServiceCollection, Action<ValidationOptions>?, IServiceCollection> addValidation =
                ValidationServiceCollectionExtensions.AddValidation;
            addValidation(builder.Services, null);
        }

        await using var app = builder.Build();
        var rules = app.MapGroup("api/v1/rules").WithStandards();
        var lenient = app.MapGroup("api/v1/lenient").WithStandards();
        var blanks = app.MapGroup("api/v1/blanks").WithStandards();

        // The request delegate generator can't resolve the Delegate Runtime(...) returns (RDG002), so the framework's
        // runtime factory builds those endpoints.
#pragma warning disable RDG002
        if (generated)
        {
            rules.MapGet("{id}/{number}/{slug}", Rules.ReadRule);
            rules.MapPost("", Rules.CreateRules);
            rules.MapPost("document", Rules.CreateDocument);
            rules.MapGet("model", Rules.ReadModel);
            rules.MapGet("counted-model", Rules.ReadCountedModel);
            rules.MapGet("bound", Rules.ReadBound);
            rules.MapPost("optional", Rules.CreateOptional);
            rules.MapPost("bulk-action", Rules.BulkAct);
            lenient.MapGet("{id}", LenientRules.ReadLenient);
            blanks.MapGet("{id}", Blanks.ReadBlanks);
            blanks.MapGet("lenient/{id}", Blanks.ReadLenientBlanks);
        }
        else
        {
            rules.MapGet("{id}/{number}/{slug}", Runtime(Rules.ReadRule));
            rules.MapPost("", Runtime(Rules.CreateRules));
            rules.MapPost("document", Runtime(Rules.CreateDocument));
            rules.MapGet("model", Runtime(Rules.ReadModel));
            rules.MapGet("counted-model", Runtime(Rules.ReadCountedModel));
            rules.MapGet("bound", Runtime(Rules.ReadBound));
            rules.MapPost("optional", Runtime(Rules.CreateOptional));
            rules.MapPost("bulk-action", Runtime(Rules.BulkAct));
            lenient.MapGet("{id}", Runtime(LenientRules.ReadLenient));
            blanks.MapGet("{id}", Runtime(Blanks.ReadBlanks));
            blanks.MapGet("lenient/{id}", Runtime(Blanks.ReadLenientBlanks));
        }
#pragma warning restore RDG002

        await using var scope = app.Services.CreateAsyncScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Method = body is null ? HttpMethods.Get : HttpMethods.Post;
        http.Request.Path = "/" + path;
        http.Request.QueryString = query.Length == 0 ? QueryString.Empty : new QueryString("?" + query);
        http.Response.Body = new MemoryStream();

        foreach (var header in headers.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = header.IndexOf(':', StringComparison.Ordinal);
            http.Request.Headers[header[..separator]] = header[(separator + 1)..];
        }

        if (body is not null)
        {
            http.Request.ContentType = "application/json";
            http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));

            // The framework reads no body unless this feature says the request may have one.
            http.Features.Set<IHttpRequestBodyDetectionFeature>(new HasBody());
        }

        var endpoint = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .Single(candidate =>
                candidate.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains(http.Request.Method) == true
                && new TemplateMatcher(TemplateParser.Parse(candidate.RoutePattern.RawText!), new RouteValueDictionary())
                    .TryMatch(http.Request.Path, http.Request.RouteValues));

        await endpoint.RequestDelegate!(http);

        return (http.Response.StatusCode, Failures(http), scope.ServiceProvider.GetRequiredService<Ran>().Value,
            scope.ServiceProvider.GetRequiredService<Received>().Arguments);
    }

    private static async Task<(int Status, List<Failure> Errors, Received.Values? Received)> SendBlanks(
        bool generated, string path, string query, string headers)
    {
        var (status, errors, _, received) = await SendAndRecord(generated, path, query, headers);

        return (status, errors, received);
    }

    private static Delegate Runtime(Delegate handler) => handler;

    private static List<Failure> Failures(HttpContext http)
    {
        http.Response.Body.Position = 0;

        if (http.Response.Body.Length == 0)
        {
            return [];
        }

        using var document = JsonDocument.Parse(http.Response.Body);

        if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("errors", out var errors))
        {
            return [];
        }

        return
        [
            .. errors.EnumerateArray().Select(error => new Failure(
                Text(error, "status"),
                Text(error, "code"),
                Text(error, "title"),
                Text(error, "detail"),
                error.TryGetProperty("source", out var source) && source.ValueKind == JsonValueKind.Object ? Text(source, "pointer") : null,
                error.TryGetProperty("source", out var named) && named.ValueKind == JsonValueKind.Object ? Text(named, "parameter") : null)),
        ];
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static EndpointFilterDelegate Filter(
        string handler, Func<HttpContext, object?> answer, Action<IServiceCollection>? configure = null)
    {
        var method = typeof(Handlers).GetMethod(handler)
            ?? typeof(SelfHostedHandlers).GetMethod(handler)
            ?? typeof(CloudHandlers).GetMethod(handler)
            ?? typeof(FilteredHandlers).GetMethod(handler)!;
        var services = new ServiceCollection();
        configure?.Invoke(services);

        return StandardEndpointFilter.Create(
            new EndpointFilterFactoryContext { MethodInfo = method, ApplicationServices = services.BuildServiceProvider() },
            context => ValueTask.FromResult(answer(context.HttpContext)));
    }

    private static async Task<object?> Run(
        string handler,
        Func<HttpContext, object?> answer,
        Action<IServiceCollection>? configure = null,
        HttpContext? http = null,
        object? argument = null)
    {
        var context = new DefaultEndpointFilterInvocationContext(
            http ?? new DefaultHttpContext(), argument is null ? [] : [argument]);

        return await Filter(handler, answer, configure)(context);
    }

    private static async Task<bool> Invoke(string handler, bool selfHosted)
    {
        var ran = false;
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddSingleton<IBitwardenEnvironment>(new StubEnvironment(selfHosted))
                .BuildServiceProvider(),
        };

        await Run(
            handler,
            _ =>
            {
                ran = true;
                return null;
            },
            http: http);

        return ran;
    }

    private static DefaultHttpContext Created(string pathBase, string path = "/api/v1/widgets/", string id = "abc")
    {
        var http = new DefaultHttpContext();
        http.Request.PathBase = pathBase;
        http.Request.Path = path;

        StandardEndpointFilter.Succeeded(
            http, new ResourceDocument<Widget> { Data = new Widget { Id = id } }, StatusCodes.Status201Created);

        return http;
    }

    public sealed record Widget : Resource;

    public sealed record Note
    {
        public string Text { get; init; } = null!;
    }

    public sealed class Received
    {
        public Values? Arguments { get; set; }

        public sealed record Values(
            string Id,
            string Required,
            string RequiredHeader,
            string? Optional,
            string? Ruled,
            string Fallback,
            string?[]? Many,
            string? OptionalHeader);
    }

    public static class Blanks
    {
        [StandardReadOne]
        public static string ReadBlanks(
            string id,
            [FromQuery] string required,
            [FromHeader(Name = "X-Required")] string requiredHeader,
            [FromServices] Received received,
            [FromQuery] string? optional = null,
            [FromQuery][StringLength(5, MinimumLength = 2)] string? ruled = null,
            [FromQuery] string fallback = "default",
            [FromQuery] string?[]? many = null,
            [FromHeader(Name = "X-Optional")] string? optionalHeader = null)
        {
            received.Arguments = new Received.Values(id, required, requiredHeader, optional, ruled, fallback, many, optionalHeader);
            return "ok";
        }

        [StandardReadOne]
        [AcceptsInvalidRequests]
        public static string ReadLenientBlanks(
            string id, [FromQuery] string required, [FromServices] Received received, [FromQuery] string? optional = null)
        {
            received.Arguments = new Received.Values(id, required, string.Empty, optional, null, string.Empty, null, null);
            return "ok";
        }
    }

    public sealed class Ran
    {
        public bool Value { get; set; }
    }

    public static class Rules
    {
        [StandardReadOne]
        public static string ReadRule(
            [StringLength(3)] string id,
            [Range(1, 100)] int number,
            [RegularExpression("^[a-z]+$")] string slug,
            [FromServices] Ran ran,
            [FromQuery][Required] string? owner = null,
            [FromQuery][Range(1, 100)] int count = 1,
            [FromQuery][StringLength(5)] string? label = null,
            [FromQuery(Name = "tag")][RegularExpression("^[a-z]+$")] string? tagged = null,
            [FromQuery][Range(1, 10)][Display(Name = "Page size")] int? size = null,
            [FromQuery][MinLength(2)] string[]? tags = null,
            [FromHeader(Name = "X-Owner")][Required] string? shelfOwner = null,
            [FromHeader(Name = "X-Count")][Range(1, 9)] int? shelfCount = null,
            [FromHeader(Name = "X-Name")][StringLength(5)] string? shelfName = null,
            [FromHeader(Name = "X-Tag")][RegularExpression("^[a-z]+$")] string? shelfTag = null)
        {
            ran.Value = true;
            return "ok";
        }

        public static string CreateRules([MaxLength(2)] List<Note> notes, [FromServices] Ran ran, [FromQuery][Range(1, 5)] int? limit = null)
        {
            ran.Value = true;
            return "ok";
        }

        public static string BulkAct(BulkAction<Widget, Note> request, [FromServices] Ran ran)
        {
            ran.Value = true;
            return "ok";
        }

        public static string CreateOptional([Required] List<Note>? notes, [FromServices] Ran ran)
        {
            ran.Value = true;
            return "ok";
        }

        public static string CreateDocument([Refuses] ResourceDocument<Widget> request, [FromServices] Ran ran)
        {
            ran.Value = true;
            return "ok";
        }

        public static string ReadCountedModel(int count, [AsParameters][Refuses] Shelf query, [FromServices] Ran ran)
        {
            ran.Value = true;
            return "ok";
        }

        public static string ReadModel([AsParameters][Refuses] Shelf query, [FromServices] Ran ran)
        {
            ran.Value = true;
            return "ok";
        }

        public static string ReadBound([Refuses] PageNumber pageNumber, [FromServices] Ran ran)
        {
            ran.Value = true;
            return "ok";
        }
    }

    public sealed class Shelf
    {
        [FromQuery]
        public string? Label { get; set; }
    }

    [AttributeUsage(AttributeTargets.Parameter)]
    public sealed class RefusesAttribute() : ValidationAttribute("The {0} is refused.")
    {
        public override bool IsValid(object? value) => false;
    }

    public static class LenientRules
    {
        [StandardReadOne]
        [AcceptsInvalidRequests]
        public static string ReadLenient([StringLength(3)] string id, [FromServices] Ran ran, [FromQuery][Range(1, 100)] int count = 1)
        {
            ran.Value = true;
            return "ok";
        }
    }

    private sealed class HasBody : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }

    private sealed record Failure(string? Status, string? Code, string? Title, string? Detail, string? Pointer, string? Parameter);

    private sealed class StubEnvironment(bool selfHosted) : IBitwardenEnvironment
    {
        public string Version => "1.0.0";

        public string? GitHash => null;

        public bool SelfHosted => selfHosted;

        public string? SelfHostFlavor => null;
    }

    private static class Handlers
    {
        [SelfHostedOnly]
        public static void SelfHostedOnly()
        {
        }

        [NotSelfHostedOnly]
        public static void NotSelfHostedOnly()
        {
        }

        public static void Anywhere()
        {
        }

        [StandardAction]
        public static void Standard()
        {
        }

#pragma warning disable IDE0060
        [NamesOrganization]
        public static void NamesOrganization(Owned owned)
        {
        }

        [NamesProvider]
        public static void NamesProvider(Owned owned)
        {
        }

        public static void TakesOwned(Owned owned)
        {
        }

        public static void TakesForm([FromForm] UploadForm form)
        {
        }
#pragma warning restore IDE0060
    }

    public sealed record UploadForm([property: FromForm(Name = "n")] int Count);

    [NotesFilter("class")]
    private static class FilteredHandlers
    {
        [NotesFilter("method")]
        public static void Filtered()
        {
        }
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    private sealed class NotesFilterAttribute(string name) : Attribute, IEndpointFilter
    {
        public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            ((List<string>)context.HttpContext.Items[typeof(NotesFilterAttribute)]!).Add(name);

            return next(context);
        }
    }

    private sealed class Provides(IEndpointFilter? filter, params string[] found) : IStandardEndpointFilterProvider
    {
        public IEndpointFilter? For(MethodInfo method, ICollection<string> problems)
        {
            foreach (var problem in found)
            {
                problems.Add(problem);
            }

            return filter;
        }
    }

    private sealed record Owned(Guid OrganizationId, Guid ProviderId) : INamesOrganization, INamesProvider;

    private sealed class PathAsLinks : IDeferredLinks
    {
        public object WithLinks(HttpRequest request) => request.Path.Value!;
    }

    private sealed class Started : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }

    private sealed class BulkActionsWithInvalidData : TheoryData<bool, string, string>
    {
        public BulkActionsWithInvalidData()
        {
            foreach (var generated in new[] { true, false })
            {
                Add(new TheoryDataRow<bool, string, string>(
                    generated, """{"ids":["a","b"],"data":[{"text":"t"},{}]}""", "/data/1/text")
                { TestDisplayName = $"One body of several, generated: {generated}" });
                Add(new TheoryDataRow<bool, string, string>(
                    generated, """{"ids":["a","b"],"data":{}}""", "/data/text")
                { TestDisplayName = $"One body for all, generated: {generated}" });
            }
        }
    }

    private sealed class RulesOnOtherKindsOfParameter : TheoryData<bool, string, string?, string>
    {
        public RulesOnOtherKindsOfParameter()
        {
            foreach (var generated in new[] { true, false })
            {
                Add(new TheoryDataRow<bool, string, string?, string>(
                    generated, "api/v1/rules/document", """{"data":{"type":"widget","attributes":{}}}""", "The request is refused.")
                { TestDisplayName = $"A resource document, generated: {generated}" });
                Add(new TheoryDataRow<bool, string, string?, string>(
                    generated, "api/v1/rules/model", null, "The query is refused.")
                { TestDisplayName = $"A query model, generated: {generated}" });
                Add(new TheoryDataRow<bool, string, string?, string>(
                    generated, "api/v1/rules/bound", null, "The pageNumber is refused.")
                { TestDisplayName = $"A parameter that binds itself, generated: {generated}" });
                Add(new TheoryDataRow<bool, string, string?, string>(
                    generated, "api/v1/rules/optional", "null", "The notes field is required.")
                { TestDisplayName = $"An optional body left out, generated: {generated}" });
            }
        }
    }

    private sealed class QueryValuesSentTwice : TheoryData<bool, string, string>
    {
        public QueryValuesSentTwice()
        {
            foreach (var generated in new[] { true, false })
            {
                Add(new TheoryDataRow<bool, string, string>(
                    generated,
                    "required=x&ruled=abcdefgh&ruled=ab",
                    "The field ruled must be a string with a minimum length of 2 and a maximum length of 5.")
                { TestDisplayName = $"The first breaks its rule, generated: {generated}" });
                Add(new TheoryDataRow<bool, string, string>(
                    generated, "required=&required=x", "The required field is required.")
                { TestDisplayName = $"The first is blank, generated: {generated}" });
            }
        }
    }

    [SelfHostedOnly]
    private static class SelfHostedHandlers
    {
        public static void SelfHostedByItsClass()
        {
        }
    }

    [NotSelfHostedOnly]
    private static class CloudHandlers
    {
        public static void NotSelfHostedByItsClass()
        {
        }
    }
}
