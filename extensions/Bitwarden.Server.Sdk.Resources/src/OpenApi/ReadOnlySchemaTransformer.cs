using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Marks each schema with its <see cref="ReadOnlyAttribute"/> members, for <see cref="ReadOnlyDocumentTransformer"/>.
/// </summary>
internal sealed class ReadOnlySchemaTransformer : IOpenApiSchemaTransformer
{
    /// <summary>
    /// The extension that holds the members' names.
    /// </summary>
    internal const string Marker = "x-bitwarden-read-only";

    public Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken)
    {
        // A member's schema may still become a component that members elsewhere share, so it is not changed here.
        var readOnly = context.JsonTypeInfo.Properties
            .Where(property => property.AttributeProvider is MemberInfo member
                && Attribute.IsDefined(member, typeof(ReadOnlyAttribute), inherit: true))
            .Select(property => (JsonNode)JsonValue.Create(property.Name))
            .ToArray();

        if (readOnly.Length > 0)
        {
            (schema.Extensions ??= new Dictionary<string, IOpenApiExtension>())[Marker] = new JsonNodeExtension(new JsonArray(readOnly));
        }

        return Task.CompletedTask;
    }
}
