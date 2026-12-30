using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Envelopes each resource in a collection document's <c>data</c>.
/// </summary>
/// <typeparam name="TDocument">The document type.</typeparam>
/// <typeparam name="T">The resource type.</typeparam>
internal abstract class CollectionJsonConverter<TDocument, T> : JsonConverter<TDocument>
    where TDocument : class
    where T : Resource
{
    /// <summary>
    /// What the document is called in a refusal.
    /// </summary>
    protected const string DocumentName = "A resource collection document";

    /// <summary>
    /// Whether each resource read is checked and cleaned as a request's: one without <c>attributes</c> refused,
    /// read-only, unknown and blank attributes dropped, strings trimmed, and an attribute that is missing or of
    /// the wrong type refused.
    /// </summary>
    protected virtual bool CleansResources => false;

    public override TDocument Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Read(DocumentJson.Read(ref reader, DocumentName), options);

    public override void Write(Utf8JsonWriter writer, TDocument value, JsonSerializerOptions options)
    {
        var document = JsonSerializer.SerializeToNode(value, typeof(TDocument), FlattenedOptions.For(options))
            as JsonObject
            ?? throw new JsonException($"{DocumentName} must serialize to a JSON object.");

        if (document[ResourceEnvelope.Data] is JsonArray data)
        {
            var fields = (value as ISparseDocument)?.Fields;
            var enveloped = Map(data, resource => ResourceEnvelope.Sparse(ResourceEnvelope.Envelope(resource), fields));
            Decorate(enveloped, value);
            document[ResourceEnvelope.Data] = enveloped;
        }

        document.WriteTo(writer, options);
    }

    /// <summary>
    /// Reads a document already parsed, flattening each resource in its <c>data</c>.
    /// </summary>
    /// <param name="document">The document, which this changes.</param>
    /// <param name="options">The caller's serializer options.</param>
    protected TDocument Read(JsonObject document, JsonSerializerOptions options)
    {
        if (CleansResources)
        {
            RequireResources(document);
        }

        if (document[ResourceEnvelope.Data] is JsonArray data)
        {
            var expected = ResourceTypes.For(typeof(T));
            var resource = CleansResources ? FlattenedOptions.For(options).GetTypeInfo(typeof(T)) : null;

            for (var itemIndex = 0; itemIndex < data.Count; itemIndex++)
            {
                if (data[itemIndex] is JsonObject element)
                {
                    ResourceEnvelope.RequireType(element, expected, $"/{ResourceEnvelope.Data}/{itemIndex}");

                    if (resource is not null && element[ResourceEnvelope.Attributes] is JsonObject attributes)
                    {
                        ResourceDocumentBinding.RequireAttributes(
                            attributes,
                            resource,
                            $"/{ResourceEnvelope.Data}/{itemIndex}/{ResourceEnvelope.Attributes}");
                    }
                }
            }

            document[ResourceEnvelope.Data] = Map(data, ResourceEnvelope.Flatten);
        }

        return document.Deserialize<TDocument>(FlattenedOptions.For(options))
            ?? throw new JsonException($"{DocumentName} must not be null.");
    }

    /// <summary>
    /// Adds whatever a document carries beside each resource, once the resources are enveloped.
    /// </summary>
    /// <param name="resources">The enveloped resources, in order.</param>
    /// <param name="value">The document being written.</param>
    protected virtual void Decorate(JsonArray resources, TDocument value)
    {
    }

    /// <summary>
    /// Refuses a request whose <c>data</c> is not a list of resources that each carry <c>attributes</c>.
    /// </summary>
    private static void RequireResources(JsonObject document)
    {
        if (document[ResourceEnvelope.Data] is not JsonArray data)
        {
            throw new ResourceContractException("\"data\" must be a list of resources.", $"/{ResourceEnvelope.Data}");
        }

        for (var itemIndex = 0; itemIndex < data.Count; itemIndex++)
        {
            if (data[itemIndex] is not JsonObject resource)
            {
                throw new ResourceContractException("A resource must be an object.", $"/{ResourceEnvelope.Data}/{itemIndex}");
            }

            if (resource[ResourceEnvelope.Attributes] is not JsonObject)
            {
                throw new ResourceContractException(
                    "A resource must carry its fields in an \"attributes\" object.",
                    $"/{ResourceEnvelope.Data}/{itemIndex}/{ResourceEnvelope.Attributes}");
            }
        }
    }

    private static JsonArray Map(JsonArray source, Func<JsonObject, JsonObject> transform)
    {
        var mapped = new JsonArray();

        foreach (var element in source)
        {
            mapped.Add(element is JsonObject resource ? transform(resource) : element?.DeepClone());
        }

        return mapped;
    }
}
