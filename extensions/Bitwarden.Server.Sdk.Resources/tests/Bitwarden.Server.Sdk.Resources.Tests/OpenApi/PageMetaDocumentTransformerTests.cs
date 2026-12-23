using Bitwarden.Server.Sdk.Resources.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class PageMetaDocumentTransformerTests
{
    [Fact]
    public async Task TransformAsync_PagedDocuments_ShareOneMeta()
    {
        var meta = new OpenApiSchema { Type = JsonSchemaType.Object, Description = "offset" };
        var document = Document(
            ("WidgetPagedListDocument", Paged(meta)),
            ("FolderPagedListDocument", Paged(new OpenApiSchema())));

        await Transform(document);

        Assert.Same(meta, document.Components!.Schemas!["PageMeta"]);
        foreach (var name in new[] { "WidgetPagedListDocument", "FolderPagedListDocument" })
        {
            var reference = Assert.IsType<OpenApiSchemaReference>(Meta(document, name));
            Assert.Equal("PageMeta", reference.Reference.Id);
        }
    }

    [Fact]
    public async Task TransformAsync_CursorDocuments_ShareTheirOwnMeta()
    {
        var offset = new OpenApiSchema { Description = "offset" };
        var cursor = new OpenApiSchema { Description = "cursor" };
        var document = Document(
            ("WidgetPagedListDocument", Paged(offset)),
            ("EventCursorListDocument", Paged(cursor)));

        await Transform(document);

        Assert.Same(offset, document.Components!.Schemas!["PageMeta"]);
        Assert.Same(cursor, document.Components.Schemas["CursorPageMeta"]);
        Assert.Equal("CursorPageMeta", Assert.IsType<OpenApiSchemaReference>(Meta(document, "EventCursorListDocument")).Reference.Id);
    }

    [Fact]
    public async Task TransformAsync_OtherDocuments_AreLeftAlone()
    {
        var meta = new OpenApiSchema();
        var document = Document(
            ("WidgetListDocument", Paged(meta)),
            ("WidgetPagedListDocument", new OpenApiSchema { Properties = new Dictionary<string, IOpenApiSchema>() }));

        await Transform(document);

        Assert.Same(meta, Meta(document, "WidgetListDocument"));
        Assert.False(document.Components!.Schemas!.ContainsKey("PageMeta"));
        Assert.False(document.Components.Schemas.ContainsKey("CursorPageMeta"));
    }

    [Theory]
    [InlineData("WidgetPagedListDocument", "PageMeta", "the paging metadata of a list")]
    [InlineData("EventCursorListDocument", "CursorPageMeta", "the paging metadata of a cursor-paged list")]
    public async Task TransformAsync_ServiceWithItsOwnTypeOfThatName_IsRefused(string list, string name, string describes)
    {
        var own = new OpenApiSchema { Properties = new Dictionary<string, IOpenApiSchema> { ["own"] = new OpenApiSchema() } };
        var document = Document((list, Paged(new OpenApiSchema())), (name, own));

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => Transform(document));

        Assert.Equal(
            $"The OpenAPI document publishes {describes} as '{name}', but the service has a type of its own published under that "
            + "name. Rename the service's type.",
            actual.Message);
        Assert.Same(own, document.Components!.Schemas![name]);
    }

    [Fact]
    public async Task TransformAsync_NoSchemas_IsLeftAlone()
    {
        var document = new OpenApiDocument();

        await Transform(document);

        Assert.Null(document.Components);
    }

    private static OpenApiSchema Paged(IOpenApiSchema meta) => new()
    {
        Type = JsonSchemaType.Object,
        Properties = new Dictionary<string, IOpenApiSchema> { ["data"] = new OpenApiSchema(), ["meta"] = meta },
    };

    private static IOpenApiSchema Meta(OpenApiDocument document, string schema) =>
        ((OpenApiSchema)document.Components!.Schemas![schema]).Properties!["meta"];

    private static OpenApiDocument Document(params (string Name, OpenApiSchema Schema)[] schemas) => new()
    {
        Components = new OpenApiComponents
        {
            Schemas = schemas.ToDictionary(schema => schema.Name, IOpenApiSchema (schema) => schema.Schema),
        },
    };

    private static Task Transform(OpenApiDocument document) =>
        OpenApiDocuments.Transform(new PageMetaDocumentTransformer(), document);
}
