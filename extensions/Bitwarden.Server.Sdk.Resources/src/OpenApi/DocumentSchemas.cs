using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Adds and replaces schemas in an OpenAPI document.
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

    /// <summary>
    /// Replaces every schema in the document, at each place it is used, with what <paramref name="replace"/> returns.
    /// </summary>
    /// <remarks>
    /// Goes no further than a reference: what it refers to is replaced once, in the components. A schema is passed to
    /// <paramref name="replace"/> before the schemas inside it.
    /// </remarks>
    public static void Replace(OpenApiDocument document, Func<IOpenApiSchema, IOpenApiSchema> replace)
    {
        ReplaceEach(document.Components?.Schemas, replace);

        foreach (var operation in DocumentOperations.All(document))
        {
            foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
            {
                parameter.Schema = ReplaceOne(parameter.Schema, replace);
                ReplaceIn(parameter.Content, replace);
            }

            ReplaceIn(operation.RequestBody?.Content, replace);

            foreach (var response in operation.Responses?.Values.OfType<OpenApiResponse>() ?? [])
            {
                ReplaceIn(response.Content, replace);

                foreach (var header in response.Headers?.Values.OfType<OpenApiHeader>() ?? [])
                {
                    header.Schema = ReplaceOne(header.Schema, replace);
                }
            }
        }
    }

    private static void ReplaceIn(IDictionary<string, OpenApiMediaType>? content, Func<IOpenApiSchema, IOpenApiSchema> replace)
    {
        foreach (var media in content?.Values ?? [])
        {
            media.Schema = ReplaceOne(media.Schema, replace);
        }
    }

    private static void ReplaceEach(IDictionary<string, IOpenApiSchema>? schemas, Func<IOpenApiSchema, IOpenApiSchema> replace)
    {
        foreach (var (name, schema) in schemas?.ToArray() ?? [])
        {
            schemas![name] = ReplaceOne(schema, replace)!;
        }
    }

    private static void ReplaceEach(IList<IOpenApiSchema>? schemas, Func<IOpenApiSchema, IOpenApiSchema> replace)
    {
        for (var schemaIndex = 0; schemaIndex < schemas?.Count; schemaIndex++)
        {
            schemas[schemaIndex] = ReplaceOne(schemas[schemaIndex], replace)!;
        }
    }

    private static IOpenApiSchema? ReplaceOne(IOpenApiSchema? schema, Func<IOpenApiSchema, IOpenApiSchema> replace)
    {
        if (schema is null)
        {
            return null;
        }

        var replaced = replace(schema);

        if (replaced is OpenApiSchema concrete)
        {
            ReplaceEach(concrete.Properties, replace);
            ReplaceEach(concrete.PatternProperties, replace);
            ReplaceEach(concrete.AllOf, replace);
            ReplaceEach(concrete.AnyOf, replace);
            ReplaceEach(concrete.OneOf, replace);
            concrete.Items = ReplaceOne(concrete.Items, replace);
            concrete.AdditionalProperties = ReplaceOne(concrete.AdditionalProperties, replace);
            concrete.Not = ReplaceOne(concrete.Not, replace);
        }

        return replaced;
    }

    private static HashSet<string> MembersOf(IOpenApiSchema schema) =>
        new(schema.Properties?.Keys ?? [], StringComparer.Ordinal);
}
