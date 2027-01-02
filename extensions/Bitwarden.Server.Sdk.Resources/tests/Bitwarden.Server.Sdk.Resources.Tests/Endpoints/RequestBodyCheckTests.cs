using System.Reflection;
using System.Text;
using System.Text.Json;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class RequestBodyCheckTests
{
    [Fact]
    public void Apply_NoRequestDelegate_Nothing()
    {
        var endpoint = Endpoint(nameof(Unguarded.Plain), inner: null);

        RequestBodyCheck.Apply(endpoint, Method(nameof(Unguarded.Plain)), Services());

        Assert.Null(endpoint.RequestDelegate);
    }

    [Fact]
    public void Apply_NoBodyAndNoAuthorization_RequestDelegateKept()
    {
        RequestDelegate inner = _ => Task.CompletedTask;
        var endpoint = Endpoint(nameof(Unguarded.Plain), inner);

        RequestBodyCheck.Apply(endpoint, Method(nameof(Unguarded.Plain)), Services());

        Assert.Same(inner, endpoint.RequestDelegate);
    }

    [Fact]
    public void Apply_Body_InferredMediaTypesLeftToTheCheck()
    {
        var endpoint = Endpoint(nameof(Handlers.Takes), _ => Task.CompletedTask);
        endpoint.Metadata.Add(new AcceptsMetadata(["application/json"], typeof(Note)));

        RequestBodyCheck.Apply(endpoint, Method(nameof(Handlers.Takes)), Services());

        Assert.Empty(endpoint.Metadata.OfType<IAcceptsMetadata>());
    }

    [Fact]
    public void Apply_BodyWithDeclaredMediaTypes_KeptForRouting()
    {
        var endpoint = Endpoint(nameof(Handlers.Takes), _ => Task.CompletedTask);
        var inferred = new AcceptsMetadata(["application/json"], typeof(Note));
        var declared = new ConsumesAttribute("application/json");
        endpoint.Metadata.Add(inferred);
        endpoint.Metadata.Add(declared);

        RequestBodyCheck.Apply(endpoint, Method(nameof(Handlers.Takes)), Services());

        Assert.Equal<object>([inferred, declared], endpoint.Metadata.OfType<IAcceptsMetadata>());
    }

    [Theory]
    [InlineData("POST")]
    [InlineData(null)]
    public void Apply_ListWithNoPlaceWhereABodyIsInferred_Throws(string? verb)
    {
        var endpoint = Endpoint(nameof(Handlers.TakesList), _ => Task.CompletedTask, verb);

        var actual = Assert.Throws<InvalidOperationException>(
            () => RequestBodyCheck.Apply(endpoint, Method(nameof(Handlers.TakesList)), Services()));

        Assert.Equal(
            "'Handlers.TakesList' takes the list 'ids' without saying where it is sent: declare [FromQuery] or [FromBody] on it.",
            actual.Message);
    }

    [Theory]
    [InlineData(nameof(Handlers.TakesList), "GET")]
    [InlineData(nameof(Handlers.TakesPlacedLists), "POST")]
    public void Apply_ListWithAKnownPlace_NotRefused(string handler, string verb)
    {
        var endpoint = Endpoint(handler, _ => Task.CompletedTask, verb);

        RequestBodyCheck.Apply(endpoint, Method(handler), Services());

        Assert.NotNull(endpoint.RequestDelegate);
    }

    [Fact]
    public async Task Body_UnreadableList_UnprocessableNamingWhere()
    {
        var (http, ran) = await Send(nameof(Handlers.TakesPlacedLists), "[1,\"x\"]", "application/json");

        Assert.False(ran.Value);
        Assert.Equal(422, http.Response.StatusCode);
        var error = Assert.Single(Errors(http));
        Assert.Equal("/1", error.GetProperty("source").GetProperty("pointer").GetString());
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("application/json; charset=utf-8")]
    [InlineData("application/vnd.api+json")]
    public async Task Body_Json_HandedOnUnchanged(string contentType)
    {
        var (http, ran) = await Send(nameof(Handlers.Takes), """{"text":"t"}""", contentType);

        Assert.True(ran.Value);
        Assert.Equal("""{"text":"t"}""", ran.Body);
        Assert.Equal(contentType, http.Request.ContentType);
    }

    [Theory]
    [InlineData("text/json")]
    [InlineData("application/json; charset=\"UTF-8\"")]
    public async Task Body_JsonTheFrameworkCannotReadAsDeclared_HandedOnAsJson(string contentType)
    {
        var (http, ran) = await Send(nameof(Handlers.Takes), """{"text":"t"}""", contentType);

        Assert.True(ran.Value);
        Assert.Equal("application/json", http.Request.ContentType);
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/xml")]
    [InlineData("application/json; charset=bogus")]
    [InlineData("application/json; charset=iso-8859-1")]
    [InlineData("application/json; charset=utf-16")]
    [InlineData("not a media type")]
    [InlineData(null)]
    public async Task Body_NotJson_UnsupportedMediaType(string? contentType)
    {
        var (http, ran) = await Send(nameof(Handlers.Takes), """{"text":"t"}""", contentType);

        Assert.False(ran.Value);
        Assert.Equal(415, http.Response.StatusCode);
    }

    // The status-code writer fills in the document, which asks for JSON.
    [Fact]
    public async Task Body_NotJson_RefusedWithoutADocument()
    {
        var (http, _) = await Send(nameof(Handlers.Takes), "text", "text/plain");

        Assert.Equal(415, http.Response.StatusCode);
        Assert.Equal(0, http.Response.Body.Length);
    }

    [Fact]
    public async Task Body_JsonInAnotherCharset_RefusedAskingForUtf8()
    {
        var (http, _) = await Send(nameof(Handlers.Takes), """{"text":"t"}""", "application/json; charset=utf-16");

        var error = Assert.Single(Errors(http));
        Assert.Equal("415", error.GetProperty("status").GetString());
        Assert.Equal("unsupported-media-type", error.GetProperty("code").GetString());
        Assert.Equal("The request body must be encoded as UTF-8.", error.GetProperty("detail").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    public async Task Body_NoneWhereRequired_Unprocessable(string body)
    {
        var (http, ran) = await Send(nameof(Handlers.Takes), body, "application/json");

        Assert.False(ran.Value);
        Assert.Equal(422, http.Response.StatusCode);
        Assert.Equal(["A non-empty request body is required."], Details(http));
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("", "application/json")]
    [InlineData("null", "application/json")]
    public async Task Body_NoneWhereOptional_HandedOn(string body, string? contentType)
    {
        var (_, ran) = await Send(nameof(Handlers.Optional), body, contentType);

        Assert.True(ran.Value);
    }

    [Fact]
    public async Task Body_Unreadable_UnprocessableNamingWhere()
    {
        var (http, ran) = await Send(nameof(Handlers.Takes), """{"text":5}""", "application/json");

        Assert.False(ran.Value);
        Assert.Equal(422, http.Response.StatusCode);
        var error = Assert.Single(Errors(http));
        Assert.Equal("/text", error.GetProperty("source").GetProperty("pointer").GetString());
    }

    [Theory]
    [InlineData("""{"ids":["a"],"data":[{"text":5}]}""", "/data/0/text")]
    [InlineData("""{"ids":["a"],"data":{"text":5}}""", "/data/text")]
    [InlineData("""{"ids":["a"],"data":[{"text":"t"},5]}""", "/data/1")]
    [InlineData("""{"ids":["a"],"data":5}""", "/data")]
    [InlineData("""{"ids":[5],"data":{"text":"t"}}""", "/ids/0")]
    public async Task Body_UnreadableBulkAction_UnprocessableNamingWhere(string body, string pointer)
    {
        var (http, ran) = await Send(nameof(Handlers.BulkActs), body, "application/json");

        Assert.False(ran.Value);
        Assert.Equal(422, http.Response.StatusCode);
        var error = Assert.Single(Errors(http));
        Assert.Equal(pointer, error.GetProperty("source").GetProperty("pointer").GetString());
    }

    public static TheoryData<string, string> UnreadableBulkInput() =>
    [
        new TheoryDataRow<string, string>(
            """{"ids":["a"],"data":[{"text":"t"},{"text":5}]}""",
            "The JSON value could not be converted to System.String. Path: $.data[1].text.")
        { TestDisplayName = "A value of the wrong type" },
        new TheoryDataRow<string, string>(
            """
            {"ids":["a"],
            "data":[{"text":nope}]}
            """,
            "'nope}]}' is an invalid JSON literal. Expected the literal 'null'. Path: $.data | LineNumber: 1 | BytePositionInLine: 17.")
        { TestDisplayName = "Malformed JSON" },
    ];

    [Theory]
    [MemberData(nameof(UnreadableBulkInput))]
    public async Task Body_UnreadableBulkInput_MessageAgreesWithThePointer(string body, string message)
    {
        var (http, _) = await Send(nameof(Handlers.BulkActs), body, "application/json");

        Assert.Equal([message], Details(http));
    }

    [Fact]
    public async Task Body_UnreadableUnderAKeyOfFiftyThousandDots_Unprocessable()
    {
        var body = JsonSerializer.Serialize(
            new { Tags = new Dictionary<string, string> { [new string('.', 50_000)] = "x" } },
            JsonSerializerOptions.Web);

        var (http, ran) = await Send(nameof(Handlers.TakesTags), body, "application/json");

        Assert.False(ran.Value);
        Assert.Equal(422, http.Response.StatusCode);
        Assert.Single(Errors(http));
    }

    [Fact]
    public async Task Body_UnreadableWithABadQueryValue_BothRefused()
    {
        var (http, _) = await Send(nameof(Handlers.WithQuery), "{nope", "application/json", "?count=many");

        Assert.Equal(422, http.Response.StatusCode);
        var details = Details(http);
        Assert.Equal(2, details.Count);
        Assert.Contains("The value 'many' is not valid.", details);
    }

    [Fact]
    public async Task Body_UnreadableWithABadMemberOfAQueryModel_BothRefused()
    {
        var (http, _) = await Send(nameof(Handlers.WithModel), "{nope", "application/json", "?Count=many");

        Assert.Equal(422, http.Response.StatusCode);
        var details = Details(http);
        Assert.Equal(2, details.Count);
        Assert.Contains("The value 'many' is not valid for Count.", details);
    }

    [Fact]
    public async Task Body_UnreadableWithARequiredFilterAbsent_BothRefused()
    {
        var (http, _) = await Send(nameof(Handlers.WithFilter), "{nope", "application/json");

        Assert.Equal(422, http.Response.StatusCode);
        Assert.Contains("The id field is required.", Details(http));
    }

    [Fact]
    public async Task Body_UnreadableWithAnUnreadableSort_TheSortsRefusal()
    {
        var actual = await Assert.ThrowsAsync<InvalidSortException>(
            () => Send(nameof(Handlers.WithSort), "{nope", "application/json", "?sort=nothing"));

        Assert.Equal("'sort' cannot be applied: it does not name a field this collection sorts by.", actual.Message);
    }

    [Fact]
    public async Task AcceptsInvalid_Unreadable_HandedOnAsNothingWithTheBytesKept()
    {
        var (http, ran) = await Send(nameof(Handlers.Lenient), "{nope", "application/json");

        Assert.True(ran.Value);
        Assert.Equal("null", ran.Body);
        Assert.Equal("{nope", Encoding.UTF8.GetString(http.Features.Get<UnreadableRequestBody>()!.Body.Span));
    }

    [Fact]
    public async Task AcceptsInvalid_NoBody_HandedOnAsNothingWithNothingKept()
    {
        var (http, ran) = await Send(nameof(Handlers.Lenient), string.Empty, null);

        Assert.True(ran.Value);
        Assert.Null(http.Features.Get<UnreadableRequestBody>());
    }

    [Fact]
    public async Task AcceptsInvalid_NotJson_StillUnsupportedMediaType()
    {
        var (http, ran) = await Send(nameof(Handlers.Lenient), "text", "text/plain");

        Assert.False(ran.Value);
        Assert.Equal(415, http.Response.StatusCode);
    }

    [Fact]
    public async Task Authorization_Declared_RunsBeforeTheBodyIsRead()
    {
        var (_, ran) = await Send(nameof(Handlers.Guarded), "not json", "text/plain");

        Assert.False(ran.Value);
        Assert.Equal(["class", "method"], ran.Authorized);
    }

    [Fact]
    public async Task Authorization_Refusing_TheHandlerNeverRuns()
    {
        var ran = new Ran();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Send(nameof(Handlers.Refused), string.Empty, null, ran: ran));

        Assert.False(ran.Value);
        Assert.Equal(["class"], ran.Authorized);
    }

    private static async Task<(DefaultHttpContext Http, Ran Ran)> Send(
        string handler,
        string body,
        string? contentType,
        string query = "",
        Ran? ran = null)
    {
        ran ??= new Ran();
        var endpoint = Endpoint(handler, async http =>
        {
            ran.Value = true;
            ran.Body = await new StreamReader(http.Request.Body).ReadToEndAsync();
        });
        var services = Services();
        RequestBodyCheck.Apply(endpoint, Method(handler), services);

        var http = new DefaultHttpContext { RequestServices = services };
        http.Items[typeof(Ran)] = ran;
        http.Request.Method = HttpMethods.Post;
        http.Request.QueryString = new QueryString(query);
        http.Request.ContentType = contentType;
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        http.Response.Body = new MemoryStream();

        await endpoint.RequestDelegate!(http);

        return (http, ran);
    }

    private static List<JsonElement> Errors(HttpContext http)
    {
        http.Response.Body.Position = 0;
        using var document = JsonDocument.Parse(http.Response.Body);

        return [.. document.RootElement.GetProperty("errors").EnumerateArray().Select(error => error.Clone())];
    }

    private static List<string?> Details(HttpContext http) =>
        [.. Errors(http).Select(error => error.GetProperty("detail").GetString())];

    private static MethodInfo Method(string name) =>
        typeof(Handlers).GetMethod(name) ?? typeof(Unguarded).GetMethod(name)!;

    private static RouteEndpointBuilder Endpoint(string handler, RequestDelegate? inner, string? verb = null)
    {
        var endpoint = new RouteEndpointBuilder(inner, RoutePatternFactory.Parse("api/v1/notes"), 0);
        endpoint.Metadata.Add(Method(handler));

        if (verb is not null)
        {
            endpoint.Metadata.Add(new HttpMethodMetadata([verb]));
        }

        return endpoint;
    }

    private static ServiceProvider Services() => new ServiceCollection().AddOptions().AddLogging().BuildServiceProvider();

    public sealed class Ran
    {
        public bool Value { get; set; }

        public string? Body { get; set; }

        public List<string> Authorized { get; } = [];
    }

    public sealed class Note
    {
        public string? Text { get; set; }
    }

    public sealed class TaggedNote
    {
        public Dictionary<string, int>? Tags { get; set; }
    }

    public sealed record Widget : Resource;

    public sealed class Paging
    {
        public int Count { get; set; }
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class RecordsAttribute(string name, bool refuse = false) : Attribute, IAuthorizesOperation
    {
        public ValueTask AuthorizeAsync(HttpContext context)
        {
            if (refuse)
            {
                throw new UnauthorizedAccessException();
            }

            ((Ran)context.Items[typeof(Ran)]!).Authorized.Add(name);

            return ValueTask.CompletedTask;
        }
    }

    [Records("class")]
    public static class Handlers
    {
#pragma warning disable IDE0060
        public static void Takes(Note note)
        {
        }

        public static void TakesList(int[] ids)
        {
        }

        public static void TakesPlacedLists([FromBody] int[] ids, [FromQuery] int[] more)
        {
        }

        public static void TakesTags(TaggedNote note)
        {
        }

        public static void Optional(Note? note)
        {
        }

        public static void BulkActs(BulkAction<Widget, Note> request)
        {
        }

        public static void WithQuery(Note note, [FromQuery] int count)
        {
        }

        public static void WithModel(Note note, [AsParameters] Paging paging)
        {
        }

        public static void WithFilter(Note note, Filter<int[]> id)
        {
        }

        public static void WithSort(Note note, Sort? sort)
        {
        }

        [AcceptsInvalidRequests]
        public static void Lenient(Note? note)
        {
        }

        [Records("method")]
        public static void Guarded(Note note)
        {
        }

        [Records("method", refuse: true)]
        public static void Refused()
        {
        }
#pragma warning restore IDE0060
    }

    public static class Unguarded
    {
        public static void Plain(int count) => _ = count;
    }
}
