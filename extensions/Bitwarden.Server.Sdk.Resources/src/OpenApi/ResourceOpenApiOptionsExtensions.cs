using Bitwarden.Server.Sdk.Resources.OpenApi;
using Microsoft.AspNetCore.OpenApi;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Extends <see cref="OpenApiOptions"/> to describe resources.
/// </summary>
public static class ResourceOpenApiOptionsExtensions
{
    /// <summary>
    /// Describes resources and their standard operations, parameters and responses as a caller sends and receives them.
    /// </summary>
    /// <remarks>
    /// Add it after transformers that work on the flat schema, such as those deciding from nullability what is
    /// required, and before anything that orders the document.
    /// </remarks>
    /// <param name="options">The document's options.</param>
    /// <returns>The options.</returns>
    public static OpenApiOptions DescribeResources(this OpenApiOptions options)
    {
        options.CreateSchemaReferenceId = SchemaNames.For;

        options.AddSchemaTransformer<ReadOnlySchemaTransformer>();
        options.AddSchemaTransformer<DefaultStringLengthSchemaTransformer>();
        options.AddSchemaTransformer<ResourceSchemaTransformer>();
        options.AddSchemaTransformer<ResourceDocumentSchemaTransformer>();
        options.AddDocumentTransformer<ReadOnlyDocumentTransformer>();
        options.AddDocumentTransformer<ResourceEnvelopeDocumentTransformer>();
        options.AddOperationTransformer<StandardResponsesOperationTransformer>();
        options.AddOperationTransformer<BulkAtomicityOperationTransformer>();
        options.AddDocumentTransformer<StandardErrorResponseDocumentTransformer>();
        options.AddDocumentTransformer<PagingDocumentTransformer>();
        options.AddDocumentTransformer<FieldsDocumentTransformer>();
        options.AddDocumentTransformer<FilteringDocumentTransformer>();
        options.AddDocumentTransformer<SortingDocumentTransformer>();
        options.AddDocumentTransformer<PageMetaDocumentTransformer>();
        options.AddDocumentTransformer<RequestBodyDescriptionDocumentTransformer>();
        options.AddDocumentTransformer<TagDocumentTransformer>();

        return options;
    }
}
