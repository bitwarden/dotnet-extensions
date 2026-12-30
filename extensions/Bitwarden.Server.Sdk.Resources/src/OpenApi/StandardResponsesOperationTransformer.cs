using Bitwarden.Server.Sdk.Resources.Endpoints;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Publishes a standard endpoint whose handler returns nothing, and declares no response, as succeeding with <c>204</c>.
/// </summary>
internal sealed class StandardResponsesOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        operation.Responses ??= new OpenApiResponses();

        // The generator infers 200 for a handler that returns nothing.
        if (AnswersNoContent(context.Description.ActionDescriptor) && operation.Responses.Remove("200"))
        {
            operation.Responses["204"] = new OpenApiResponse
            {
                Description = "The request succeeded. There is no response body.",
            };
        }

        return Task.CompletedTask;
    }

    private static bool AnswersNoContent(ActionDescriptor action) =>
        OperationMethods.Of(action) is { } method
        && StandardOperationShape.ReturnsNothing(method.ReturnType)
        && action.EndpointMetadata.OfType<StandardEndpointMetadata>().Any()
        && !action.EndpointMetadata.Any(DeclaresAResponse);

    // A standard operation's own metadata carries its status with neither a type nor a content type.
    private static bool DeclaresAResponse(object metadata) =>
        metadata is IApiResponseMetadataProvider
        || (metadata is IProducesResponseTypeMetadata response
            && ((response.Type is not null && response.Type != typeof(void)) || response.ContentTypes.Any()));
}
