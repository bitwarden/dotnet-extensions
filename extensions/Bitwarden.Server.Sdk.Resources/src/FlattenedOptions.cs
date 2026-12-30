using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Caches, per caller-supplied options instance, a copy with the document converter removed.
/// </summary>
/// <remarks>
/// A document converter serializes its own document type, and would call itself forever with the converter still
/// there. The copy is cached because System.Text.Json builds its type metadata once per options instance.
/// </remarks>
internal static class FlattenedOptions
{
    private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonSerializerOptions> Cache = new();

    public static JsonSerializerOptions For(JsonSerializerOptions options) =>
        Cache.GetValue(options, static source =>
        {
            var flattened = new JsonSerializerOptions(source);

            for (var converterIndex = flattened.Converters.Count - 1; converterIndex >= 0; converterIndex--)
            {
                if (flattened.Converters[converterIndex] is ResourceDocumentJsonConverterFactory)
                {
                    flattened.Converters.RemoveAt(converterIndex);
                }
            }

            return flattened;
        });
}
