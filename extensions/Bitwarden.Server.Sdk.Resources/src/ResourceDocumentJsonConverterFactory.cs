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
    /// The generic documents whose resource is written enveloped.
    /// </summary>
    private static readonly HashSet<Type> Enveloped =
    [
        typeof(ResourceDocument<>),
        typeof(ResourceListDocument<>),
        typeof(PagedResourceListDocument<>),
        typeof(CursorPagedResourceListDocument<>),
        typeof(BulkCreate<>),
        typeof(BulkCreatedDocument<>),
        typeof(BulkReplace<>),
    ];

    /// <inheritdoc />
    public override bool CanConvert(Type typeToConvert)
        => typeToConvert.IsGenericType && Enveloped.Contains(typeToConvert.GetGenericTypeDefinition());

    /// <inheritdoc />
    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var resource = typeToConvert.GetGenericArguments()[0];

        var definition = typeToConvert.GetGenericTypeDefinition();

        var converter = definition == typeof(ResourceDocument<>) ? typeof(ResourceDocumentJsonConverter<>)
            : definition == typeof(ResourceListDocument<>) ? typeof(ResourceListJsonConverter<>)
            : definition == typeof(CursorPagedResourceListDocument<>) ? typeof(CursorPagedResourceListJsonConverter<>)
            : definition == typeof(BulkCreate<>) ? typeof(BulkCreateJsonConverter<>)
            : definition == typeof(BulkCreatedDocument<>) ? typeof(BulkCreatedJsonConverter<>)
            : definition == typeof(BulkReplace<>) ? typeof(BulkReplaceJsonConverter<>)
            : typeof(PagedResourceListJsonConverter<>);

        return (JsonConverter)Activator.CreateInstance(converter.MakeGenericType(resource))!;
    }
}
