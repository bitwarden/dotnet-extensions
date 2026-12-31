using System.Text.Json;
using System.Text.Json.Nodes;
using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Moves a resource's members into and out of the <c>attributes</c> envelope.
/// </summary>
internal static class ResourceEnvelope
{
    internal const string Attributes = "attributes";
    internal const string Data = "data";
    internal const string Id = "id";
    internal const string Lid = "lid";
    internal const string Type = "type";

    /// <summary>
    /// Turns <c>{id, type, attributes:{…}}</c> into the flat shape the record declares.
    /// </summary>
    /// <remarks>
    /// Only <c>id</c> and <c>type</c> are read from beside <c>attributes</c>, matched exactly.
    /// Anything else there is dropped, so a member marked <see cref="ReadOnlyAttribute"/> cannot
    /// reach the resource unchecked. Inside <c>attributes</c>, an <c>id</c> or <c>type</c> is
    /// dropped in any case.
    /// </remarks>
    public static JsonObject Flatten(JsonObject enveloped)
    {
        var flattened = new JsonObject();

        if (enveloped.TryGetPropertyValue(Attributes, out var attributes) && attributes is JsonObject attributeObject)
        {
            foreach (var attribute in attributeObject)
            {
                if (!IsIdentity(attribute.Key))
                {
                    flattened[attribute.Key] = attribute.Value?.DeepClone();
                }
            }
        }

        // After the attributes: a serializer's message about an attribute names its place in this text.
        foreach (var identity in (string[])[Id, Type])
        {
            if (enveloped.TryGetPropertyValue(identity, out var value))
            {
                flattened[identity] = value?.DeepClone();
            }
        }

        return flattened;
    }

    /// <summary>
    /// Refuses a resource whose <c>type</c> is missing or is not the one expected.
    /// </summary>
    /// <param name="resource">The resource object as it arrived.</param>
    /// <param name="expected">The only type this resource may declare.</param>
    /// <param name="pointer">A JSON Pointer to the resource within the document.</param>
    /// <exception cref="ResourceContractException">The type is absent, not a string, or not <paramref name="expected"/>.</exception>
    public static void RequireType(JsonObject resource, string expected, string pointer)
    {
        if (!resource.TryGetPropertyValue(Type, out var declared)
            || declared is not JsonValue value
            || value.GetValueKind() != JsonValueKind.String)
        {
            throw new ResourceContractException(
                $"A resource must declare \"{Type}\": \"{expected}\".", $"{pointer}/{Type}");
        }

        var actual = value.GetValue<string>();

        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new ResourceContractException(ErrorDetails.InvalidResourceType(expected, actual), $"{pointer}/{Type}");
        }
    }

    /// <summary>
    /// Turns the flat record shape into <c>{id, type, attributes:{…}}</c>.
    /// </summary>
    /// <remarks>
    /// <c>attributes</c> is always written, even when empty: the published schema requires it.
    /// </remarks>
    public static JsonObject Envelope(JsonObject flattened)
    {
        var enveloped = new JsonObject();

        foreach (var identity in (string[])[Id, Type])
        {
            if (flattened.TryGetPropertyValue(identity, out var value) && value is not null)
            {
                enveloped[identity] = value.DeepClone();
            }
        }

        var attributes = new JsonObject();

        foreach (var member in flattened)
        {
            if (member.Key is Id or Type)
            {
                continue;
            }

            attributes[member.Key] = member.Value?.DeepClone();
        }

        enveloped[Attributes] = attributes;

        return enveloped;
    }

    /// <summary>
    /// Leaves out of an enveloped resource every attribute a sparse fieldset did not ask for.
    /// </summary>
    /// <param name="enveloped">The resource, as <see cref="Envelope"/> made it; changed in place.</param>
    /// <param name="fields">The attributes asked for, or null for every one.</param>
    /// <returns>The same resource.</returns>
    public static JsonObject Sparse(JsonObject enveloped, IReadOnlySet<string>? fields)
    {
        if (fields is null || enveloped[Attributes] is not JsonObject attributes)
        {
            return enveloped;
        }

        // An emptied attributes object stays: the schema requires it.
        foreach (var name in attributes.Select(attribute => attribute.Key).Where(name => !fields.Contains(name)).ToList())
        {
            attributes.Remove(name);
        }

        return enveloped;
    }

    /// <summary>
    /// Whether a name is <c>data</c> in another casing, which a case-insensitive deserializer would read as it.
    /// </summary>
    internal static bool IsDataInAnotherCasing(string name) =>
        name != Data && string.Equals(name, Data, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a name is one of the envelope's own members rather than an attribute, in any case.
    /// </summary>
    private static bool IsIdentity(string name) =>
        string.Equals(name, Id, StringComparison.OrdinalIgnoreCase) || string.Equals(name, Type, StringComparison.OrdinalIgnoreCase);
}
