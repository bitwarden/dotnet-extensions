using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Gives every operation a <c>default</c> response of <see cref="ErrorResponse"/>.
/// </summary>
/// <remarks>
/// An operation transformer that asks for the schema of a type no endpoint mentions gets an empty one.
/// </remarks>
internal sealed class StandardErrorResponseDocumentTransformer : IOpenApiDocumentTransformer
{
    private const string SchemaName = nameof(ErrorResponse);
    private const string ErrorSchemaName = nameof(Error);
    private const string SourceSchemaName = nameof(ErrorSource);

    public async Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (document.Paths is null)
        {
            return;
        }

        var schema = await context.GetOrCreateSchemaAsync(typeof(ErrorResponse), null, cancellationToken);

        Name(document, schema);

        var reference = DocumentSchemas.Publish(document, SchemaName, schema, "every operation's error response");

        foreach (var operation in DocumentOperations.All(document))
        {
            (operation.Responses ??= new OpenApiResponses())["default"] = new OpenApiResponse
            {
                Description = "The request did not succeed. The body describes why.",
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/json"] = new() { Schema = reference },
                },
            };
        }
    }

    /// <summary>
    /// Names the schemas of <see cref="Error"/> and <see cref="ErrorSource"/>, which the generator inlines in a
    /// schema requested by a document transformer.
    /// </summary>
    private static void Name(OpenApiDocument document, IOpenApiSchema response)
    {
        if (response is not OpenApiSchema { Properties: not null } responseSchema
            || !responseSchema.Properties.TryGetValue("errors", out var errors)
            || errors is not OpenApiSchema { Items: OpenApiSchema error } list)
        {
            return;
        }

        if (error.Properties?.TryGetValue("source", out var source) == true && source is OpenApiSchema)
        {
            error.Properties["source"] = DocumentSchemas.Publish(document, SourceSchemaName, source, "the source of an error");
        }

        list.Items = DocumentSchemas.Publish(document, ErrorSchemaName, error, "an error");
    }
}
