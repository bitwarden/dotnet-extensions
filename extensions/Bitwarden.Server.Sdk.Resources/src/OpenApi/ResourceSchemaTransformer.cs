using System.Text.Json.Nodes;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Marks the schemas of resources and of the documents that carry them, for
/// <see cref="ResourceEnvelopeDocumentTransformer"/>.
/// </summary>
/// <remarks>
/// The document stage cannot tell which C# type a schema came from.
/// </remarks>
internal sealed class ResourceSchemaTransformer : IOpenApiSchemaTransformer
{
    /// <summary>
    /// The extension that holds the resource type.
    /// </summary>
    internal const string Marker = "x-bitwarden-resource";

    /// <summary>
    /// The extension on a document whose <c>data</c> is a resource, or a list of them.
    /// </summary>
    internal const string DocumentMarker = "x-bitwarden-resource-document";

    private static readonly HashSet<Type> Documents =
    [
        typeof(ResourceDocument<>), typeof(ResourceListDocument<>), typeof(PagedResourceListDocument<>),
        typeof(CursorPagedResourceListDocument<>), typeof(BulkCreatedDocument<>), typeof(BulkCreate<>), typeof(BulkReplace<>),
    ];

    public Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken)
    {
        var type = context.JsonTypeInfo.Type;

        if (typeof(Resource).IsAssignableFrom(type))
        {
            Mark(schema, Marker, ResourceTypes.For(type));
        }
        else if (type.IsGenericType && Documents.Contains(type.GetGenericTypeDefinition()))
        {
            Mark(schema, DocumentMarker, true);
        }

        return Task.CompletedTask;
    }

    private static void Mark(OpenApiSchema schema, string marker, JsonNode value) =>
        (schema.Extensions ??= new Dictionary<string, IOpenApiExtension>())[marker] = new JsonNodeExtension(value);
}
