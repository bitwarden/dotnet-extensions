using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Adds schemas to an OpenAPI document.
/// </summary>
internal static class DocumentSchemas
{
    /// <summary>
    /// Adds a schema to the document's components, in place of one that has the same members.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="name">The schema's name.</param>
    /// <param name="schema">The schema.</param>
    /// <param name="describes">What the schema describes, for the message.</param>
    /// <returns>A reference to it.</returns>
    /// <exception cref="InvalidOperationException">The name belongs to a schema with other members.</exception>
    public static OpenApiSchemaReference Publish(OpenApiDocument document, string name, IOpenApiSchema schema, string describes)
    {
        document.Components ??= new OpenApiComponents();
        var schemas = document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();

        if (schemas.TryGetValue(name, out var existing) && !MembersOf(existing).SetEquals(MembersOf(schema)))
        {
            throw new InvalidOperationException(
                $"The OpenAPI document publishes {describes} as '{name}', but the service has a type of its own published under "
                + "that name. Rename the service's type.");
        }

        schemas[name] = schema;

        return new OpenApiSchemaReference(name, document);
    }

    private static HashSet<string> MembersOf(IOpenApiSchema schema) =>
        new(schema.Properties?.Keys ?? [], StringComparer.Ordinal);
}
