using System.Reflection;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Names and describes the tag of each endpoints class, from its <see cref="ApiTagAttribute"/> or, without a
/// name there, by splitting the tag's name into words.
/// </summary>
internal sealed class TagDocumentTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        var generated = new HashSet<string>(StringComparer.Ordinal);
        var published = new Dictionary<string, OpenApiTag>(StringComparer.Ordinal);

        foreach (var (description, operation) in DocumentOperations.Described(document, context))
        {
            if (Named(description.ActionDescriptor) is not { } named)
            {
                continue;
            }

            var declared = named.Declaring.GetCustomAttribute<ApiTagAttribute>(inherit: false);
            var name = declared?.Name ?? PascalCaseWords.Separate(named.Tag, ' ');

            if (!published.TryGetValue(name, out var tag))
            {
                tag = new OpenApiTag { Name = name };
                published.Add(name, tag);
            }

            tag.Description ??= string.IsNullOrWhiteSpace(declared?.Description) ? null : declared.Description;
            generated.Add(named.Tag);
            Retag(document, operation, named.Tag, name);
        }

        Declare(document, generated, published);

        return Task.CompletedTask;
    }

    /// <summary>
    /// The tag the generator gives a standard operation, and the class that declares its handler.
    /// </summary>
    private static (string Tag, Type Declaring)? Named(ActionDescriptor action) =>
        action.EndpointMetadata?.OfType<StandardEndpointMetadata>().Any() == true
        && OperationMethods.Of(action)?.DeclaringType is { } declaring
        // The generator tags an operation with its "controller" route value.
        && action.RouteValues.TryGetValue("controller", out var tag) && tag is not null
            ? (tag, declaring)
            : null;

    private static void Retag(OpenApiDocument document, OpenApiOperation operation, string generated, string published)
    {
        if (operation.Tags is not { Count: > 0 })
        {
            return;
        }

        var tags = operation.Tags
            .Select(tag => tag.Name == generated ? new OpenApiTagReference(published, document) : tag)
            .ToArray();

        operation.Tags.Clear();

        foreach (var tag in tags)
        {
            operation.Tags.Add(tag);
        }
    }

    /// <summary>
    /// Lists the published tags in the document, keeping any other except a generated one that no operation carries now.
    /// </summary>
    private static void Declare(OpenApiDocument document, HashSet<string> generated, Dictionary<string, OpenApiTag> published)
    {
        var carried = DocumentOperations.All(document)
            .SelectMany(operation => operation.Tags ?? new HashSet<OpenApiTagReference>())
            .Select(tag => tag.Name)
            .ToHashSet(StringComparer.Ordinal);

        var kept = document.Tags?
            .Where(tag => tag.Name is not { } name
                || (!published.ContainsKey(name) && (!generated.Contains(name) || carried.Contains(name))))
            .ToArray() ?? [];

        document.Tags = new HashSet<OpenApiTag>([.. published.Values, .. kept]);
    }
}
