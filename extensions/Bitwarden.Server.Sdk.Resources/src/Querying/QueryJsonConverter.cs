using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// Reads a <see cref="Query"/> from the JSON Logic object a caller sends.
/// </summary>
internal sealed class QueryJsonConverter : JsonConverter<Query>
{
    public override Query Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);

        return Query.Parse(document.RootElement.Clone());
    }

    public override void Write(Utf8JsonWriter writer, Query value, JsonSerializerOptions options) =>
        throw new NotSupportedException(
            "A query is something a caller sends, never something a service returns.");
}
