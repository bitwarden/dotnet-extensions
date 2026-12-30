using System.Text.Json;
using System.Text.Json.Serialization;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Applies the <c>attributes</c> envelope to the resources inside a document.
/// </summary>
/// <remarks>
/// Converts the documents and not <see cref="Resource"/> itself: a type with a converter reports no properties
/// through System.Text.Json's metadata, which would leave its published schema empty.
/// </remarks>
public sealed class ResourceDocumentJsonConverterFactory : JsonConverterFactory
{
    /// <summary>
    /// The converter for each generic document whose resource is written enveloped.
    /// </summary>
    private static readonly Dictionary<Type, Type> Converters = new()
    {
        [typeof(ResourceDocument<>)] = typeof(ResourceDocumentJsonConverter<>),
        [typeof(ResourceListDocument<>)] = typeof(ResourceListJsonConverter<>),
        [typeof(PagedResourceListDocument<>)] = typeof(PagedResourceListJsonConverter<>),
        [typeof(CursorPagedResourceListDocument<>)] = typeof(CursorPagedResourceListJsonConverter<>),
        [typeof(BulkCreate<>)] = typeof(BulkCreateJsonConverter<>),
        [typeof(BulkCreatedDocument<>)] = typeof(BulkCreatedJsonConverter<>),
        [typeof(BulkReplace<>)] = typeof(BulkReplaceJsonConverter<>),
    };

    /// <inheritdoc />
    public override bool CanConvert(Type typeToConvert)
        => typeToConvert.IsGenericType && Converters.ContainsKey(typeToConvert.GetGenericTypeDefinition());

    /// <inheritdoc />
    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var converter = Converters[typeToConvert.GetGenericTypeDefinition()];
        var resource = typeToConvert.GetGenericArguments()[0];

        return (JsonConverter)Activator.CreateInstance(converter.MakeGenericType(resource))!;
    }
}
