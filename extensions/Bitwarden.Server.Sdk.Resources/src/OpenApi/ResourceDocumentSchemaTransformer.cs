using System.Text.Json.Serialization;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Describes the members of a resource document.
/// </summary>
/// <remarks>
/// A type with a <see cref="JsonConverter"/> reports no properties, and the generator gives it an empty schema.
/// </remarks>
internal sealed class ResourceDocumentSchemaTransformer : IOpenApiSchemaTransformer
{
    private const string MetaName = "meta";

    private const string MetaDescription = "Information about the response rather than the resources in it. "
        + "May carry fields beyond those named here.";

    public async Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken)
    {
        var documentType = context.JsonTypeInfo.Type;

        if (!documentType.IsGenericType)
        {
            return;
        }

        var definition = documentType.GetGenericTypeDefinition();

        if (definition == typeof(BulkCreate<>) || definition == typeof(BulkReplace<>))
        {
            var items = await context.GetOrCreateSchemaAsync(documentType.GetGenericArguments()[0], null, cancellationToken);

            schema.Type = JsonSchemaType.Object;
            schema.Properties = new Dictionary<string, IOpenApiSchema>
            {
                [ResourceEnvelope.Data] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Array,
                    Items = items,
                    Description = definition == typeof(BulkCreate<>)
                        ? "The resources to create, each shaped as the single create expects it. Each "
                          + "may also carry \"lid\", beside \"type\": a non-empty string of the caller's "
                          + "choosing, unique within the request, echoed on the resource created from it."
                        : null,
                },
            };
            schema.Required = new HashSet<string> { ResourceEnvelope.Data };

            return;
        }

        // The lid is only described: every other operation shares the resource's schema and never returns one.
        if (definition == typeof(BulkCreatedDocument<>))
        {
            var created = await context.GetOrCreateSchemaAsync(documentType.GetGenericArguments()[0], null, cancellationToken);

            schema.Type = JsonSchemaType.Object;
            schema.Properties = new Dictionary<string, IOpenApiSchema>
            {
                [ResourceEnvelope.Data] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Array,
                    Items = created,
                    Description = "The created resources, in the order the request named them. Each "
                        + "carries the \"lid\" its item was sent with, beside \"id\" and \"type\", "
                        + "when it was sent with one.",
                },
                [MetaName] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Description = MetaDescription,
                    ReadOnly = true,
                    AdditionalProperties = new OpenApiSchema(),
                    Properties = new Dictionary<string, IOpenApiSchema>
                    {
                        ["affectedCount"] = Count("How many resources were created."),
                    },
                    Required = new HashSet<string> { "affectedCount" },
                },
            };
            schema.Required = new HashSet<string> { ResourceEnvelope.Data, MetaName };

            return;
        }

        var single = definition == typeof(ResourceDocument<>);
        var paged = definition == typeof(PagedResourceListDocument<>);
        var cursor = definition == typeof(CursorPagedResourceListDocument<>);

        if (!single && !paged && !cursor && definition != typeof(ResourceListDocument<>))
        {
            return;
        }

        var resource = documentType.GetGenericArguments()[0];
        var resourceSchema = await context.GetOrCreateSchemaAsync(resource, null, cancellationToken);

        schema.Type = JsonSchemaType.Object;
        schema.Properties = new Dictionary<string, IOpenApiSchema>
        {
            [ResourceEnvelope.Data] = single
                ? resourceSchema
                : new OpenApiSchema { Type = JsonSchemaType.Array, Items = resourceSchema },
            [MetaName] = Meta(
                paged ? Paging.Offset : cursor ? Paging.Cursor : Paging.None,
                IsReadOnly(documentType, nameof(ResourceDocument<Resource>.Meta))),
        };

        if (paged)
        {
            schema.Properties["links"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Description = "Where the rest of the collection is. A link that would not go "
                    + "anywhere is absent.",
                ReadOnly = true,
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    ["first"] = Link("The first page."),
                    ["prev"] = Link("The page before this one."),
                    ["next"] = Link("The page after this one."),
                    ["last"] = Link("The last page."),
                },
            };
        }

        schema.Required = new HashSet<string> { ResourceEnvelope.Data };
    }

    /// <summary>
    /// The schema of <c>meta</c>, naming the members a paged read carries and allowing others.
    /// </summary>
    private static OpenApiSchema Meta(Paging paging, bool readOnly)
    {
        var schema = new OpenApiSchema
        {
            Type = JsonSchemaType.Object | JsonSchemaType.Null,
            Description = MetaDescription,
            ReadOnly = readOnly,
            AdditionalProperties = new OpenApiSchema(),
        };

        if (paging == Paging.Offset)
        {
            schema.Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["pageCount"] = Count("How many pages there are. At least one: an empty collection is one empty page."),
                ["pageNumber"] = Count("Which page this is, from 1."),
                ["pageSize"] = Count("How many resources a page holds."),
                ["totalCount"] = Count("How many resources match, across every page."),
            };
            schema.Required = new HashSet<string> { "pageCount", "pageNumber", "pageSize", "totalCount" };
        }

        if (paging == Paging.Cursor)
        {
            schema.Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["pageSize"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Integer,
                    Format = "int32",
                    Description = "How many resources the page could hold.",
                },
                ["hasMore"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Boolean,
                    Description = "Whether more resources follow this page.",
                },
                ["cursor"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Description = "What to send as `page[after]` for the next page. Opaque: pass it "
                        + "back unchanged. Absent on the last page.",
                },
            };
            schema.Required = new HashSet<string> { "pageSize", "hasMore" };
        }

        return schema;
    }

    private static OpenApiSchema Count(string description) =>
        new() { Type = JsonSchemaType.Integer, Format = "int32", Description = description };

    private static OpenApiSchema Link(string description) =>
        new() { Type = JsonSchemaType.String, Description = description };

    private static bool IsReadOnly(Type documentType, string member) =>
        documentType.GetProperty(member)?.IsDefined(typeof(ReadOnlyAttribute), inherit: true) == true;

    /// <summary>
    /// How a collection is paged, which decides the members of its <c>meta</c>.
    /// </summary>
    private enum Paging
    {
        None,
        Offset,
        Cursor,
    }
}
