using System.Text.Json.Serialization.Metadata;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Names the schemas in an OpenAPI document.
/// </summary>
internal static class SchemaNames
{
    /// <summary>
    /// Names a document after its resource, and any other type as the generator does.
    /// </summary>
    /// <param name="type">The type being described.</param>
    /// <returns>The schema's name in <c>components/schemas</c>, or null to inline it wherever it is used.</returns>
    public static string? For(JsonTypeInfo type)
    {
        var clrType = Nullable.GetUnderlyingType(type.Type) ?? type.Type;

        // Read from the query and never part of a payload, so no operation would refer to the schema.
        if (RequestParameters.IsQueryType(clrType)
            || clrType == typeof(Page)
            || (clrType.IsGenericType && clrType.GetGenericTypeDefinition() == typeof(Range<>)))
        {
            return null;
        }

        if (clrType.IsEnum)
        {
            return null;
        }

        if (!clrType.IsGenericType)
        {
            return Default(type);
        }

        var definition = clrType.GetGenericTypeDefinition();
        var resource = clrType.GetGenericArguments()[0].Name;

        if (definition == typeof(ResourceDocument<>))
        {
            return $"{resource}Document";
        }

        if (definition == typeof(ResourceListDocument<>))
        {
            return $"{resource}ListDocument";
        }

        if (definition == typeof(PagedResourceListDocument<>))
        {
            return $"{resource}PagedListDocument";
        }

        if (definition == typeof(BulkCreatedDocument<>))
        {
            return $"{resource}BulkCreatedDocument";
        }

        if (definition == typeof(CursorPagedResourceListDocument<>))
        {
            return $"{resource}CursorListDocument";
        }

        return Default(type);
    }

    private static string? Default(JsonTypeInfo type) => OpenApiOptions.CreateDefaultSchemaReferenceId(type);
}
