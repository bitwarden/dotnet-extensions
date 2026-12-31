using System.Text.Json.Nodes;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Envelopes what a bulk create made, echoing each item's <c>lid</c> beside its <c>id</c>.
/// </summary>
/// <typeparam name="T">The resource type.</typeparam>
internal sealed class BulkCreatedJsonConverter<T>
    : CollectionJsonConverter<BulkCreatedDocument<T>, T> where T : Resource
{
    protected override void Decorate(JsonArray resources, BulkCreatedDocument<T> value)
    {
        if (value.LocalIds is not { } localIds)
        {
            return;
        }

        for (var itemIndex = 0; itemIndex < resources.Count && itemIndex < localIds.Count; itemIndex++)
        {
            if (localIds[itemIndex] is not { } localId || resources[itemIndex] is not JsonObject resource)
            {
                continue;
            }

            // Beside id and type, ahead of the attributes, where the standards place it.
            var rebuilt = new JsonObject();

            foreach (var member in resource.ToList())
            {
                resource.Remove(member.Key);

                if (member.Key == ResourceEnvelope.Attributes)
                {
                    rebuilt[ResourceEnvelope.Lid] = localId;
                }

                rebuilt[member.Key] = member.Value;
            }

            resources[itemIndex] = rebuilt;
        }
    }
}
