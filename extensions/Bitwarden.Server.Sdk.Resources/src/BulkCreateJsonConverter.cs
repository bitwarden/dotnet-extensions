using System.Text.Json;
using System.Text.Json.Nodes;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Envelopes the resources a bulk create carries, and takes each item's <c>lid</c> off it.
/// </summary>
/// <typeparam name="T">The resource type.</typeparam>
internal sealed class BulkCreateJsonConverter<T>
    : CollectionJsonConverter<BulkCreate<T>, T> where T : Resource
{
    protected override bool CleansResources => true;

    public override BulkCreate<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var document = DocumentJson.Read(ref reader, DocumentName);
        var localIds = new List<string?>();

        if (document[ResourceEnvelope.Data] is JsonArray data)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);

            for (var itemIndex = 0; itemIndex < data.Count; itemIndex++)
            {
                if (data[itemIndex] is JsonObject element)
                {
                    localIds.Add(TakeLocalId(element, $"/{ResourceEnvelope.Data}/{itemIndex}", seen));
                }
            }
        }

        var request = Read(document, options);
        request.LocalIds = localIds;

        return request;
    }

    private static string? TakeLocalId(JsonObject element, string pointer, HashSet<string> seen)
    {
        if (!element.TryGetPropertyValue(ResourceEnvelope.Lid, out var written))
        {
            return null;
        }

        element.Remove(ResourceEnvelope.Lid);

        if (written is not JsonValue value
            || value.GetValueKind() != JsonValueKind.String
            || value.GetValue<string>() is not { Length: > 0 } localId)
        {
            throw new ResourceContractException(
                "A \"lid\" is a non-empty string the caller chooses.", $"{pointer}/{ResourceEnvelope.Lid}");
        }

        if (!seen.Add(localId))
        {
            throw new ResourceContractException(
                "Two items carry the same \"lid\". Each item's local identifier must be its own.",
                $"{pointer}/{ResourceEnvelope.Lid}");
        }

        return localId;
    }
}
