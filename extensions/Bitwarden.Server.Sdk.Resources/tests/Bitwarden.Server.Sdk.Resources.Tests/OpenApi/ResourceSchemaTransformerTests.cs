using System.Text.Json;
using Bitwarden.Server.Sdk.Resources.OpenApi;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class ResourceSchemaTransformerTests
{
    [Theory]
    [InlineData(typeof(SsoConfig), "sso-config")]
    [InlineData(typeof(Renamed), "widget-thing")]
    public async Task TransformAsync_Resource_IsMarkedWithItsType(Type type, string expected)
    {
        var schema = new OpenApiSchema
        {
            Properties = new Dictionary<string, IOpenApiSchema> { ["label"] = new OpenApiSchema() },
        };

        await Transform(schema, type);

        var marker = Assert.IsType<JsonNodeExtension>(schema.Extensions![ResourceSchemaTransformer.Marker]);
        Assert.Equal(expected, marker.Node.GetValue<string>());
        Assert.Equal(["label"], schema.Properties.Keys);
    }

    [Fact]
    public async Task TransformAsync_ExistingExtensions_AreKept()
    {
        var schema = new OpenApiSchema
        {
            Extensions = new Dictionary<string, IOpenApiExtension> { ["x-other"] = new JsonNodeExtension("kept") },
        };

        await Transform(schema, typeof(SsoConfig));

        Assert.Equal([ResourceSchemaTransformer.Marker, "x-other"], schema.Extensions.Keys.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(typeof(ResourceDocument<SsoConfig>))]
    [InlineData(typeof(ResourceListDocument<SsoConfig>))]
    [InlineData(typeof(PagedResourceListDocument<SsoConfig>))]
    [InlineData(typeof(CursorPagedResourceListDocument<SsoConfig>))]
    [InlineData(typeof(BulkCreatedDocument<SsoConfig>))]
    [InlineData(typeof(BulkCreate<SsoConfig>))]
    [InlineData(typeof(BulkReplace<SsoConfig>))]
    public async Task TransformAsync_DocumentOfResources_IsMarkedAsOne(Type type)
    {
        var schema = new OpenApiSchema();

        await Transform(schema, type);

        Assert.Equal([ResourceSchemaTransformer.DocumentMarker], schema.Extensions!.Keys);
    }

    [Theory]
    [InlineData(typeof(string))]
    [InlineData(typeof(List<SsoConfig>))]
    [InlineData(typeof(BulkDelete<SsoConfig>))]
    public async Task TransformAsync_AnythingElse_IsNotMarked(Type type)
    {
        var schema = new OpenApiSchema();

        await Transform(schema, type);

        Assert.Null(schema.Extensions);
    }

    private static Task Transform(OpenApiSchema schema, Type type) =>
        new ResourceSchemaTransformer().TransformAsync(schema, new OpenApiSchemaTransformerContext
        {
            DocumentName = "v1",
            JsonTypeInfo = JsonSerializerOptions.Web.GetTypeInfo(type),
            JsonPropertyInfo = null,
            ParameterDescription = null,
            ApplicationServices = new ServiceCollection().BuildServiceProvider(),
        }, TestContext.Current.CancellationToken);

    public sealed record SsoConfig : Resource
    {
        public string? Label { get; init; }
    }

    [ResourceType("widget-thing")]
    public sealed record Renamed : Resource;
}
