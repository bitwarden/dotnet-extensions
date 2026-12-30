using System.Text.Json;
using System.Text.Json.Nodes;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Reads the JSON of a document inside its converter.
/// </summary>
internal static class DocumentJson
{
    /// <summary>
    /// The document as an object, without any member that is <c>data</c> in another casing.
    /// </summary>
    /// <param name="reader">The reader, at the document's first token.</param>
    /// <param name="document">What the document is called in a refusal.</param>
    /// <exception cref="JsonException">It is not an object, repeats a member's name, or holds half a surrogate pair.</exception>
    public static JsonObject Read(ref Utf8JsonReader reader, string document)
    {
        if (JsonNode.Parse(ref reader) is not JsonObject members)
        {
            throw new JsonException($"{document} must be a JSON object.");
        }

        try
        {
            ResourceDocumentBinding.ReadText(members);
        }
        catch (Exception malformed) when (malformed is ArgumentException or InvalidOperationException)
        {
            // The parser accepts a repeated name and half a surrogate pair, and reading either one throws.
            throw new JsonException($"{document} must not repeat a member's name or hold text that is not valid Unicode.");
        }

        // A case-insensitive deserializer would read "Data" instead of the "data" the converter checks.
        foreach (var member in members.Select(member => member.Key).ToArray())
        {
            if (member != ResourceEnvelope.Data && string.Equals(member, ResourceEnvelope.Data, StringComparison.OrdinalIgnoreCase))
            {
                members.Remove(member);
            }
        }

        return members;
    }
}
