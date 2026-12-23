using Bitwarden.Server.Sdk.Resources.Endpoints;
using Bitwarden.Server.Sdk.Resources.OpenApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class TagDocumentTransformerTests
{
    [Fact]
    public async Task TransformAsync_ClassNamingItsTag_PublishedWithItsNameAndDescription()
    {
        var document = Document(("sso", "SsoConfigs"));

        await Transform(document, Endpoint("sso", "SsoConfigs", typeof(SsoConfigsEndpoints)));

        Assert.Equal(["Single sign-on: How members sign in."], Tags(document));
        Assert.Equal(["Single sign-on"], TagsOf(document, "sso"));
    }

    [Fact]
    public async Task TransformAsync_ClassWithoutAName_SplitIntoWords()
    {
        var document = Document(("users", "ProviderUsers"));

        await Transform(document, Endpoint("users", "ProviderUsers", typeof(ProviderUsersEndpoints)));

        Assert.Equal(["Provider Users: "], Tags(document));
        Assert.Equal(["Provider Users"], TagsOf(document, "users"));
    }

    [Fact]
    public async Task TransformAsync_EndpointInAnotherDocument_ItsTagIsNotPublished()
    {
        var document = Document(("users", "ProviderUsers"));

        await Transform(
            document,
            Endpoint("users", "ProviderUsers", typeof(ProviderUsersEndpoints)),
            Endpoint("sso", "SsoConfigs", typeof(SsoConfigsEndpoints)));

        Assert.Equal(["Provider Users: "], Tags(document));
    }

    [Fact]
    public async Task TransformAsync_ClassesWithOneNameAndTheirOwnTags_EachItsOwn()
    {
        var document = Document(("mine", "Groups"), ("theirs", "Groups"));

        await Transform(
            document,
            Endpoint("mine", "Groups", typeof(Mine.GroupsEndpoints)),
            Endpoint("theirs", "Groups", typeof(Theirs.GroupsEndpoints)));

        Assert.Equal(["My groups: The caller's.", "Their groups: Everyone else's."], Tags(document));
        Assert.Equal(["My groups"], TagsOf(document, "mine"));
        Assert.Equal(["Their groups"], TagsOf(document, "theirs"));
    }

    [Fact]
    public async Task TransformAsync_ClassesSharingATag_DescribedByTheFirstThatDescribesIt()
    {
        var document = Document(("blank", "Blank"), ("sso", "SsoConfigs"), ("second", "Second"));

        await Transform(
            document,
            Endpoint("blank", "Blank", typeof(BlankEndpoints)),
            Endpoint("sso", "SsoConfigs", typeof(SsoConfigsEndpoints)),
            Endpoint("second", "Second", typeof(SecondEndpoints)));

        Assert.Equal(["Single sign-on: How members sign in."], Tags(document));
    }

    [Theory]
    [InlineData("sso", "/sso")]
    [InlineData("sso/", "/sso")]
    [InlineData("sso/{id}", "/sso/{id}")]
    [InlineData("sso/{id:int}", "/sso/{id}")]
    [InlineData("sso/{id?}", "/sso/{id}")]
    [InlineData("sso/{id=5}", "/sso/{id}")]
    [InlineData("sso/{*id}", "/sso/{id}")]
    [InlineData("sso/{**id}", "/sso/{id}")]
    [InlineData("sso/{id}.{format?}", "/sso/{id}.{format}")]
    [InlineData("sso/{id:regex(^\\d{{2}}$)}/keys", "/sso/{id}/keys")]
    public async Task TransformAsync_GeneratedDocument_TagsEveryShapeOfRoute(string route, string path)
    {
        var document = await OpenApiDocuments.Generate(
            options => options.AddDocumentTransformer<TagDocumentTransformer>(),
            app => app.MapGet(route, SsoConfigsEndpoints.List).WithMetadata(StandardEndpointMetadata.Instance));

        var published = Assert.Single(document.Paths);
        Assert.Equal(path, published.Key);
        Assert.Equal(["Single sign-on"], published.Value.Operations![HttpMethod.Get].Tags!.Select(tag => tag.Name!));
    }

    [Fact]
    public async Task TransformAsync_EndpointInAnotherDocumentAtTheSamePath_ItsTagIsNotPublished()
    {
        var document = await OpenApiDocuments.Generate(
            options => options.AddDocumentTransformer<TagDocumentTransformer>(),
            app =>
            {
                app.MapGet("things", ProviderUsersEndpoints.List)
                    .RequireHost("public.example").WithMetadata(StandardEndpointMetadata.Instance);
                app.MapGet("things", SsoConfigsEndpoints.List)
                    .RequireHost("internal.example").WithGroupName("internal").WithMetadata(StandardEndpointMetadata.Instance);
            });

        Assert.Equal(["Provider Users Endpoints: "], Tags(document));
    }

    [Fact]
    public async Task TransformAsync_OtherTags_AreKept()
    {
        var document = Document(("users", "ProviderUsers"), ("plain", "Plain"));
        document.Tags!.Add(new OpenApiTag { Name = "Authored", Description = "Written by hand." });
        document.Paths["/users"].Operations![HttpMethod.Get].Tags!.Add(new OpenApiTagReference("Authored", document));

        await Transform(
            document,
            Endpoint("users", "ProviderUsers", typeof(ProviderUsersEndpoints)),
            Endpoint("plain", "Plain", typeof(SsoConfigsEndpoints), standard: false));

        Assert.Equal(["Provider Users: ", "Plain: ", "Authored: Written by hand."], Tags(document));
        Assert.Equal(["Provider Users", "Authored"], TagsOf(document, "users"));
        Assert.Equal(["Plain"], TagsOf(document, "plain"));
    }

    [Fact]
    public async Task TransformAsync_GeneratedTagAPlainEndpointStillCarries_IsKept()
    {
        var document = Document(("sso", "SsoConfigs"), ("plain", "SsoConfigs"));

        await Transform(
            document,
            Endpoint("sso", "SsoConfigs", typeof(SsoConfigsEndpoints)),
            Endpoint("plain", "SsoConfigs", typeof(SsoConfigsEndpoints), standard: false));

        Assert.Equal(["Single sign-on: How members sign in.", "SsoConfigs: "], Tags(document));
        Assert.Equal(["SsoConfigs"], TagsOf(document, "plain"));
    }

    [Fact]
    public async Task TransformAsync_StandardEndpointWithoutTags_StaysWithoutThem()
    {
        var document = Document(("users", "ProviderUsers"));
        document.Paths["/users"].Operations![HttpMethod.Get] = new OpenApiOperation();

        await Transform(document, Endpoint("users", "ProviderUsers", typeof(ProviderUsersEndpoints)));

        Assert.Null(document.Paths["/users"].Operations![HttpMethod.Get].Tags);
    }

    private static string[] Tags(OpenApiDocument document) => [.. document.Tags!.Select(tag => $"{tag.Name}: {tag.Description}")];

    private static string[] TagsOf(OpenApiDocument document, string path) =>
        [.. document.Paths["/" + path].Operations![HttpMethod.Get].Tags!.Select(tag => tag.Name!)];

    // As the generator leaves it: each operation tagged with its "controller", and each tag listed once.
    private static OpenApiDocument Document(params (string Path, string Tag)[] operations)
    {
        var document = new OpenApiDocument
        {
            Paths = [],
            Tags = new HashSet<OpenApiTag>(operations.Select(operation => operation.Tag).Distinct().Select(tag => new OpenApiTag { Name = tag })),
        };

        foreach (var (path, tag) in operations)
        {
            document.Paths.Add("/" + path, new OpenApiPathItem
            {
                Operations = new Dictionary<HttpMethod, OpenApiOperation>
                {
                    [HttpMethod.Get] = new() { Tags = new HashSet<OpenApiTagReference> { new(tag, document) } },
                },
            });
        }

        return document;
    }

    private static ApiDescription Endpoint(string path, string controller, Type declaring, bool standard = true)
    {
        var description = OpenApiDocuments.Describe(declaring.GetMethod("List")!, path: path);
        description.ActionDescriptor.RouteValues["controller"] = controller;

        if (standard)
        {
            description.ActionDescriptor.EndpointMetadata.Add(StandardEndpointMetadata.Instance);
        }

        return description;
    }

    private static Task Transform(OpenApiDocument document, params ApiDescription[] descriptions) =>
        OpenApiDocuments.Transform(new TagDocumentTransformer(), document, descriptions);

    [ApiTag("Single sign-on", Description = "How members sign in.")]
    public static class SsoConfigsEndpoints
    {
        public static void List()
        {
        }
    }

    [ApiTag("Single sign-on", Description = " ")]
    public static class BlankEndpoints
    {
        public static void List()
        {
        }
    }

    [ApiTag("Single sign-on", Description = "Written later.")]
    public static class SecondEndpoints
    {
        public static void List()
        {
        }
    }

    public static class ProviderUsersEndpoints
    {
        public static void List()
        {
        }
    }

    public static class Mine
    {
        [ApiTag("My groups", Description = "The caller's.")]
        public static class GroupsEndpoints
        {
            public static void List()
            {
            }
        }
    }

    public static class Theirs
    {
        [ApiTag("Their groups", Description = "Everyone else's.")]
        public static class GroupsEndpoints
        {
            public static void List()
            {
            }
        }
    }
}
