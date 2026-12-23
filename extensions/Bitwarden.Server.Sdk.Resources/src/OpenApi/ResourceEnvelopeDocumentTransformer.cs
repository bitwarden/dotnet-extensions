using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Moves a resource schema's members under <c>attributes</c> where a document carries the resource, and limits its
/// <c>type</c> to the resource's own.
/// </summary>
/// <remarks>
/// <para>
/// A resource anywhere else, such as a member of another resource, is written flat, so it is published as a schema of its
/// own.
/// </para>
/// <para>
/// Must run at the document stage: schema transformers, such as the framework's for XML documentation, find a
/// resource's members only where the record declares them.
/// </para>
/// </remarks>
internal sealed class ResourceEnvelopeDocumentTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (document.Components?.Schemas is null)
        {
            return Task.CompletedTask;
        }

        var schemas = document.Components.Schemas.ToDictionary(StringComparer.Ordinal);
        var documents = schemas.Values.OfType<OpenApiSchema>().Where(TryTakeDocument).ToArray();
        var carried = documents.Select(CarriedResource).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var enveloped = carried.ToHashSet(StringComparer.Ordinal);
        IncludeAlternatives(schemas, enveloped);

        var flat = ReferToFlat(document, documents, schemas, enveloped);
        IncludeAlternatives(schemas, flat);

        foreach (var (name, schema) in schemas)
        {
            if (schema is not OpenApiSchema resource)
            {
                continue;
            }

            if (TryTakeResourceType(resource, out var resourceType))
            {
                LimitType(resource, resourceType);
            }
            else if (carried.Contains(name) || !enveloped.Contains(name))
            {
                // The generator does not mark the schema of a polymorphic resource's own base type.
                continue;
            }

            if (flat.Contains(name))
            {
                DocumentSchemas.Publish(document, FlatName(name), FlatCopy(document, resource), $"'{name}' as a member of another type");
            }

            if (enveloped.Contains(name))
            {
                Envelope(document, name, resource);
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Adds the schemas a polymorphic resource may be, for each resource named.
    /// </summary>
    private static void IncludeAlternatives(Dictionary<string, IOpenApiSchema> schemas, HashSet<string> names)
    {
        var unread = new Queue<string>(names);

        while (unread.TryDequeue(out var name))
        {
            if (!schemas.TryGetValue(name, out var schema))
            {
                continue;
            }

            foreach (var alternative in (schema.AnyOf ?? []).OfType<OpenApiSchemaReference>())
            {
                if (alternative.Reference.Id is { } id && names.Add(id))
                {
                    unread.Enqueue(id);
                }
            }
        }
    }

    /// <summary>
    /// A copy of a resource's schema whose alternatives are flat too.
    /// </summary>
    private static OpenApiSchema FlatCopy(OpenApiDocument document, OpenApiSchema resource)
    {
        var copy = (OpenApiSchema)resource.CreateShallowCopy();
        copy.AnyOf = copy.AnyOf?
            .Select(alternative => alternative is OpenApiSchemaReference reference ? FlatReference(reference) : alternative).ToList();

        if (copy.Discriminator is { Mapping: { } mapping } discriminator)
        {
            copy.Discriminator = new OpenApiDiscriminator(discriminator)
            {
                Mapping = mapping.ToDictionary(entry => entry.Key, entry => FlatReference(entry.Value)),
            };
        }

        return copy;

        OpenApiSchemaReference FlatReference(OpenApiSchemaReference reference) => new(FlatName(reference.Reference.Id!), document);
    }

    /// <summary>
    /// Refers to a flat schema wherever an enveloped resource is used outside a document's <c>data</c>.
    /// </summary>
    /// <returns>The resources that need a flat schema.</returns>
    private static HashSet<string> ReferToFlat(
        OpenApiDocument document,
        OpenApiSchema[] documents,
        Dictionary<string, IOpenApiSchema> schemas,
        HashSet<string> enveloped)
    {
        var flat = new HashSet<string>(StringComparer.Ordinal);
        var data = documents
            .Where(carrier => carrier.Properties?.ContainsKey(ResourceEnvelope.Data) == true)
            .Select(carrier => (Carrier: carrier, Data: carrier.Properties![ResourceEnvelope.Data]))
            .ToArray();
        var polymorphic = enveloped
            .Select(name => schemas.GetValueOrDefault(name))
            .OfType<OpenApiSchema>()
            .Select(schema => (Schema: schema, schema.AnyOf))
            .ToArray();

        // Held aside, so that every reference left is to a flat resource.
        foreach (var (carrier, _) in data)
        {
            carrier.Properties!.Remove(ResourceEnvelope.Data);
        }

        foreach (var (schema, _) in polymorphic)
        {
            schema.AnyOf = null;
        }

        DocumentSchemas.Replace(document, schema =>
        {
            if (schema is not OpenApiSchemaReference { Reference.Id: { } name } || !enveloped.Contains(name))
            {
                return schema;
            }

            flat.Add(name);
            return new OpenApiSchemaReference(FlatName(name), document);
        });

        foreach (var (carrier, resource) in data)
        {
            carrier.Properties = new Dictionary<string, IOpenApiSchema>(
                [new(ResourceEnvelope.Data, resource), .. carrier.Properties!]);
        }

        foreach (var (schema, alternatives) in polymorphic)
        {
            schema.AnyOf = alternatives;
        }

        return flat;
    }

    private static string FlatName(string resource) => $"Flat{resource}";

    /// <summary>
    /// The name of the resource in a document's <c>data</c>, or null when it refers to none.
    /// </summary>
    private static string? CarriedResource(OpenApiSchema document) =>
        document.Properties?.TryGetValue(ResourceEnvelope.Data, out var data) == true
            ? ((data as OpenApiSchemaReference) ?? data.Items as OpenApiSchemaReference)?.Reference.Id
            : null;

    /// <summary>
    /// Removes the marker <see cref="ResourceSchemaTransformer"/> left on a document; false when there is none.
    /// </summary>
    private static bool TryTakeDocument(OpenApiSchema schema) =>
        schema.Extensions?.Remove(ResourceSchemaTransformer.DocumentMarker) == true;

    /// <summary>
    /// Reads and removes the marker <see cref="ResourceSchemaTransformer"/> left on a resource; false when there is none.
    /// </summary>
    private static bool TryTakeResourceType(OpenApiSchema schema, out string resourceType)
    {
        resourceType = string.Empty;

        if (schema.Extensions?.TryGetValue(ResourceSchemaTransformer.Marker, out var marker) != true
            || marker is not JsonNodeExtension { Node: JsonValue value }
            || value.GetValueKind() != JsonValueKind.String)
        {
            return false;
        }

        schema.Extensions.Remove(ResourceSchemaTransformer.Marker);
        resourceType = value.GetValue<string>();

        return true;
    }

    /// <summary>
    /// Permits only this resource's <c>type</c>.
    /// </summary>
    private static void LimitType(OpenApiSchema schema, string resourceType)
    {
        if (schema.Properties?.TryGetValue(ResourceEnvelope.Type, out var property) == true
            && property is OpenApiSchema type)
        {
            type.Type = JsonSchemaType.String;
            type.Enum = [JsonValue.Create(resourceType)];
        }
    }

    /// <summary>
    /// Requires <c>type</c>, and moves every member but it and <c>id</c> to a schema of their own, named for the resource.
    /// </summary>
    private static void Envelope(OpenApiDocument document, string resourceName, OpenApiSchema schema)
    {
        // The member it names moves under attributes, where a discriminator cannot reach.
        schema.Discriminator = null;

        if (schema.Properties is null)
        {
            return;
        }

        if (schema.Properties.TryGetValue(ResourceEnvelope.Type, out var type) && type is OpenApiSchema)
        {
            (schema.Required ??= new HashSet<string>()).Add(ResourceEnvelope.Type);
        }

        var attributes = schema.Properties
            .Where(property => property.Key is not (ResourceEnvelope.Id or ResourceEnvelope.Type))
            .ToArray();

        if (attributes.Length == 0)
        {
            return;
        }

        var attributeSchema = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Description = "The resource's attributes.",
            Properties = new Dictionary<string, IOpenApiSchema>(),
        };

        foreach (var (name, property) in attributes)
        {
            attributeSchema.Properties[name] = property;
            schema.Properties.Remove(name);

            if (schema.Required?.Remove(name) == true)
            {
                (attributeSchema.Required ??= new HashSet<string>()).Add(name);
            }
        }

        schema.Properties[ResourceEnvelope.Attributes] = DocumentSchemas.Publish(
            document, $"{resourceName}Attributes", attributeSchema, $"the attributes of '{resourceName}'");
        (schema.Required ??= new HashSet<string>()).Add(ResourceEnvelope.Attributes);
    }
}
