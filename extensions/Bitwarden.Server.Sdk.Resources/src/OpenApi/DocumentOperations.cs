using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Finds the operations in an OpenAPI document.
/// </summary>
internal static class DocumentOperations
{
    /// <summary>
    /// Every operation in the document.
    /// </summary>
    public static IEnumerable<OpenApiOperation> All(OpenApiDocument document) =>
        document.Paths?.Values
            .Where(path => path.Operations is not null)
            .SelectMany(path => path.Operations!.Values) ?? [];

    /// <summary>
    /// Each API description that has an operation in the document, with that operation.
    /// </summary>
    public static IEnumerable<(ApiDescription Description, OpenApiOperation Operation)> Described(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context)
    {
        if (document.Paths is null)
        {
            yield break;
        }

        // The groups hold every endpoint in the service, whichever document it belongs to.
        var options = context.ApplicationServices.GetService<IOptionsMonitor<OpenApiOptions>>()?.Get(context.DocumentName);

        foreach (var description in context.DescriptionGroups.SelectMany(group => group.Items))
        {
            if (options?.ShouldInclude(description) != false
                && document.Paths.TryGetValue(PathOf(description), out var path)
                && path.Operations is not null
                && description.HttpMethod is not null
                && path.Operations.TryGetValue(HttpMethod.Parse(description.HttpMethod), out var operation))
            {
                yield return (description, operation);
            }
        }
    }

    /// <summary>
    /// The key the generator gives the endpoint's path, in which a route parameter is only its name in braces.
    /// </summary>
    private static string PathOf(ApiDescription description) =>
        "/" + string.Join('/', RoutePatternFactory.Parse(description.RelativePath ?? string.Empty).PathSegments
            .Select(segment => string.Concat(segment.Parts.Select(part => part switch
            {
                RoutePatternLiteralPart literal => literal.Content,
                RoutePatternSeparatorPart separator => separator.Content,
                RoutePatternParameterPart parameter => $"{{{parameter.Name}}}",
                _ => string.Empty,
            }))));
}
