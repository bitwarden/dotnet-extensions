using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Publishes the paging metadata as one shared schema for paged documents and one for cursor-paged documents.
/// </summary>
/// <remarks>
/// Must run at the document stage: a reference created while schemas are still being built does not survive into the
/// finished document.
/// </remarks>
internal sealed class PageMetaDocumentTransformer : IOpenApiDocumentTransformer
{
    private const string Meta = "meta";
    private const string PagedSchemaName = "PageMeta";
    private const string PagedSuffix = "PagedListDocument";
    private const string CursorSchemaName = "CursorPageMeta";
    private const string CursorSuffix = "CursorListDocument";

    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (document.Components?.Schemas is null)
        {
            return Task.CompletedTask;
        }

        Share(document, PagedSuffix, PagedSchemaName, "the paging metadata of a list");
        Share(document, CursorSuffix, CursorSchemaName, "the paging metadata of a cursor-paged list");

        return Task.CompletedTask;
    }

    /// <summary>
    /// Registers the first matching document's metadata under a name, and refers every matching document to it.
    /// </summary>
    private static void Share(OpenApiDocument document, string suffix, string name, string describes)
    {
        var schemas = document.Components!.Schemas!;

        var documents = schemas
            .Where(entry => entry.Key.EndsWith(suffix, StringComparison.Ordinal))
            .Select(entry => entry.Value)
            .OfType<OpenApiSchema>()
            .Where(schema => schema.Properties?.ContainsKey(Meta) == true)
            .ToArray();

        if (documents.Length == 0)
        {
            return;
        }

        var shared = DocumentSchemas.Publish(document, name, documents[0].Properties![Meta], describes);

        foreach (var schema in documents)
        {
            schema.Properties![Meta] = shared;
        }
    }
}
