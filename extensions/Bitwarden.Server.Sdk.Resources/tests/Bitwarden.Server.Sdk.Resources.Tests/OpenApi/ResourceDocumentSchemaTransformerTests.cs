using Bitwarden.Server.Sdk.Resources.OpenApi;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class ResourceDocumentSchemaTransformerTests
{
    private const string MetaDescription = "Information about the response rather than the resources in it. "
        + "May carry fields beyond those named here.";

    [Fact]
    public async Task TransformAsync_SingleDocument_ItsResourceAndOpenMeta()
    {
        var schema = await Schema("SprocketDocument", app => app.MapGet("one", ResourceDocument<Sprocket> () => null!));

        Assert.Equal(JsonSchemaType.Object, schema.Type);
        Assert.Equal(["data", "meta"], schema.Properties!.Keys);
        Assert.Equal(["data"], schema.Required!);
        Assert.Equal("Sprocket", Reference(schema.Properties["data"]));
        Assert.Equal(JsonSchemaType.Object | JsonSchemaType.Null, schema.Properties["meta"].Type);
        Assert.Equal(MetaDescription, schema.Properties["meta"].Description);
        Assert.True(schema.Properties["meta"].ReadOnly);
        Assert.NotNull(schema.Properties["meta"].AdditionalProperties);
        Assert.Null(schema.Properties["meta"].Properties);
    }

    [Fact]
    public async Task TransformAsync_ListDocument_AnArrayOfItsResource()
    {
        var schema = await Schema("SprocketListDocument", app => app.MapGet("list", ResourceListDocument<Sprocket> () => null!));

        Assert.Equal(["data", "meta"], schema.Properties!.Keys);
        Assert.Equal(["data"], schema.Required!);
        Assert.Equal(JsonSchemaType.Array, schema.Properties["data"].Type);
        Assert.Equal("Sprocket", Reference(schema.Properties["data"].Items));
        Assert.Null(schema.Properties["meta"].Properties);
    }

    [Fact]
    public async Task TransformAsync_PagedListDocument_CountsAndLinks()
    {
        var schema = await Schema("SprocketPagedListDocument", app => app.MapGet("paged", PagedResourceListDocument<Sprocket> () => null!));

        Assert.Equal(["data", "meta", "links"], schema.Properties!.Keys);
        Assert.Equal(["data"], schema.Required!);
        Assert.Equal("Sprocket", Reference(schema.Properties["data"].Items));

        var meta = schema.Properties["meta"];
        Assert.Equal(
            [
                "pageCount: How many pages there are. At least one: an empty collection is one empty page.",
                "pageNumber: Which page this is, from 1.",
                "pageSize: How many resources a page holds.",
                "totalCount: How many resources match, across every page.",
            ],
            Described(meta));
        Assert.All(meta.Properties!.Values, count => Assert.Equal((JsonSchemaType.Integer, "int32"), (count.Type, count.Format)));
        Assert.Equal(["pageCount", "pageNumber", "pageSize", "totalCount"], meta.Required!);

        var links = schema.Properties["links"];
        Assert.Equal("Where the rest of the collection is. A link that would not go anywhere is absent.", links.Description);
        Assert.True(links.ReadOnly);
        Assert.Equal(
            ["first: The first page.", "prev: The page before this one.", "next: The page after this one.", "last: The last page."],
            Described(links));
        Assert.All(links.Properties!.Values, link => Assert.Equal(JsonSchemaType.String, link.Type));
    }

    [Fact]
    public async Task TransformAsync_CursorPagedListDocument_ItsCursor()
    {
        var schema = await Schema("SprocketCursorListDocument", app => app.MapGet("events", CursorPagedResourceListDocument<Sprocket> () => null!));

        Assert.Equal(["data", "meta"], schema.Properties!.Keys);

        var meta = schema.Properties["meta"];
        Assert.Equal(
            [
                "pageSize: How many resources the page could hold.",
                "hasMore: Whether more resources follow this page.",
                "cursor: What to send as `page[after]` for the next page. Opaque: pass it back unchanged. Absent on the last page.",
            ],
            Described(meta));
        Assert.Equal(
            [JsonSchemaType.Integer, JsonSchemaType.Boolean, JsonSchemaType.String],
            meta.Properties!.Values.Select(member => member.Type!.Value));
        Assert.Equal(["pageSize", "hasMore"], meta.Required!);
    }

    [Fact]
    public async Task TransformAsync_BulkCreatedDocument_ItsResourcesAndCount()
    {
        var schema = await Schema("SprocketBulkCreatedDocument", app => app.MapGet("created", BulkCreatedDocument<Sprocket> () => null!));

        Assert.Equal(["data", "meta"], schema.Properties!.Keys);
        Assert.Equal(["data", "meta"], schema.Required!);
        Assert.Equal("Sprocket", Reference(schema.Properties["data"].Items));
        Assert.Equal(
            "The created resources, in the order the request named them. Each carries the \"lid\" its item was sent with, "
            + "beside \"id\" and \"type\", when it was sent with one.",
            schema.Properties["data"].Description);
        Assert.Equal(["affectedCount: How many resources were created."], Described(schema.Properties["meta"]));
        Assert.Equal(["affectedCount"], schema.Properties["meta"].Required!);
        Assert.True(schema.Properties["meta"].ReadOnly);
    }

    [Fact]
    public async Task TransformAsync_BulkCreate_AnArrayDescribingTheLid()
    {
        var schema = await Schema("BulkCreateOfSprocket", app => app.MapPost("create", ([FromBody] BulkCreate<Sprocket> request) => string.Empty));

        Assert.Equal(["data"], schema.Properties!.Keys);
        Assert.Equal(["data"], schema.Required!);
        Assert.Equal("Sprocket", Reference(schema.Properties["data"].Items));
        Assert.Equal(
            "The resources to create, each shaped as the single create expects it. Each may also carry \"lid\", beside \"type\": "
            + "a non-empty string of the caller's choosing, unique within the request, echoed on the resource created from it.",
            schema.Properties["data"].Description);
    }

    [Fact]
    public async Task TransformAsync_BulkReplace_AnArrayWithNoDescription()
    {
        var schema = await Schema("BulkReplaceOfSprocket", app => app.MapPut("replace", ([FromBody] BulkReplace<Sprocket> request) => string.Empty));

        Assert.Equal(["data"], schema.Properties!.Keys);
        Assert.Equal("Sprocket", Reference(schema.Properties["data"].Items));
        Assert.Null(schema.Properties["data"].Description);
    }

    [Fact]
    public async Task TransformAsync_AnythingElse_IsLeftAlone()
    {
        var schema = await Schema("BoxOfSprocket", app => app.MapGet("box", Box<Sprocket> () => null!));

        Assert.Equal(["content"], schema.Properties!.Keys);
    }

    private static async Task<IOpenApiSchema> Schema(string name, Action<WebApplication> map)
    {
        var document = await OpenApiDocuments.Generate(
            options =>
            {
                options.CreateSchemaReferenceId = SchemaNames.For;
                options.AddSchemaTransformer<ResourceDocumentSchemaTransformer>();
            },
            map);

        return document.Components!.Schemas![name];
    }

    private static string? Reference(IOpenApiSchema? schema) => Assert.IsType<OpenApiSchemaReference>(schema).Reference.Id;

    private static string[] Described(IOpenApiSchema schema) =>
        [.. schema.Properties!.Select(member => $"{member.Key}: {member.Value.Description}")];

    public sealed record Sprocket : Resource
    {
        public string? Name { get; init; }
    }

    public sealed class Box<T>
    {
        public T? Content { get; init; }
    }
}
