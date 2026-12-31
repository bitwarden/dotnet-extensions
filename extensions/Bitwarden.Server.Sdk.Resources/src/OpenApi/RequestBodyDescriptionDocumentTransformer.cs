using Bitwarden.Server.Sdk.Resources.Endpoints;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Describes each operation's request body.
/// </summary>
/// <remarks>
/// .NET's XML comment support pairs a request body with a <c>&lt;param&gt;</c> comment by position, and usually
/// picks the cancellation token's. It does so in an operation transformer, and those all run before document
/// transformers.
/// </remarks>
internal sealed class RequestBodyDescriptionDocumentTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        foreach (var (description, operation) in DocumentOperations.Described(document, context))
        {
            if (operation.RequestBody is null)
            {
                continue;
            }

            if (Describe(description, operation) is { } body)
            {
                operation.RequestBody.Description = body;
            }
        }

        return Task.CompletedTask;
    }

    private static string? Describe(ApiDescription description, OpenApiOperation operation)
    {
        var standard = description.ActionDescriptor.EndpointMetadata
            .OfType<IStandardOperation>()
            .FirstOrDefault();

        if (standard is StandardActionAttribute action)
        {
            return PayloadSummary(operation) ?? $"Arguments for the {action.Action} action.";
        }

        if (Bulk(description, standard) is { } bulk)
        {
            return bulk;
        }

        var resource = description.ActionDescriptor.Parameters
            .Select(parameter => parameter.ParameterType)
            .Where(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ResourceDocument<>))
            .Select(type => ResourceTypes.For(type.GetGenericArguments()[0]))
            .FirstOrDefault();

        if (resource is null)
        {
            return standard is null && Mispaired(description)
                ? PayloadSummary(operation) ?? "The request body."
                : null;
        }

        return standard?.SuccessStatus(returnsValue: true) == StatusCodes.Status201Created
            ? $"The {resource} to create."
            : $"What the {resource} should become. An attribute left unset is cleared, not kept.";
    }

    /// <summary>
    /// The summary of the body's own type, or null where it has none.
    /// </summary>
    private static string? PayloadSummary(OpenApiOperation operation) =>
        operation.RequestBody?.Content?.Values
            .Select(media => media.Schema?.Description)
            .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));

    private static string Targeted(Targeting targeting) => targeting switch
    {
        Targeting.Ids => "named by 'ids'",
        Targeting.Filter => "described by 'filter'",
        _ => "named by 'ids' or described by 'filter'",
    };

    private static bool TakesInput(ApiDescription description) =>
        description.ActionDescriptor.Parameters.Any(parameter => BulkBodies.HasPlainData(parameter.ParameterType));

    /// <summary>
    /// Whether a cancellation token follows the body, which .NET then describes with the token's comment.
    /// </summary>
    private static bool Mispaired(ApiDescription description)
    {
        var parameters = description.ActionDescriptor.Parameters;
        var bodyIndex = parameters.ToList().FindIndex(parameter =>
            parameter.BindingInfo?.BindingSource == BindingSource.Body);

        return bodyIndex >= 0
            && parameters.Skip(bodyIndex + 1).Any(parameter => parameter.ParameterType == typeof(CancellationToken));
    }

    /// <summary>
    /// The description of a bulk operation's or a search's body, or null for any other operation.
    /// </summary>
    private static string? Bulk(ApiDescription description, IStandardOperation? standard)
    {
        var resource = description.ActionDescriptor.Parameters
            .Select(parameter => parameter.ParameterType)
            .Where(BulkBodies.Contains)
            .Select(type => ResourceTypes.For(type.GetGenericArguments()[0]))
            .FirstOrDefault();

        if (resource is null)
        {
            return null;
        }

        var targeted = Targeted((standard as IBulkOperation)?.Targeting ?? Targeting.Either);

        return standard switch
        {
            StandardBulkCreateAttribute =>
                $"The {resource} resources to create, each as a single create takes it.",
            StandardBulkReplaceAttribute =>
                $"The {resource} resources to replace, each carrying its identifier. An attribute "
                + "left unset is cleared, not kept.",
            StandardBulkUpdateAttribute =>
                $"The fields to change, and which {resource} resources to change, "
                + $"{targeted}. A field left out is left alone.",
            StandardBulkDeleteAttribute =>
                $"Which {resource} resources to delete, {targeted}.",
            StandardBulkActionAttribute action when TakesInput(description) =>
                $"Which {resource} resources to {action.Action}, {targeted}, and "
                + "what the action is given for them.",
            StandardBulkActionAttribute action =>
                $"Which {resource} resources to {action.Action}, {targeted}.",
            StandardSearchAttribute =>
                $"The filter selecting which {resource} resources to return.",
            _ => null,
        };
    }
}
