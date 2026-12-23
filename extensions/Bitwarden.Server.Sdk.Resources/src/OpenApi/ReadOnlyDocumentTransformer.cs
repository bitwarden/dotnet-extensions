using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Publishes every <see cref="ReadOnlyAttribute"/> member as <c>readOnly</c>, without changing the schema of its type.
/// </summary>
internal sealed class ReadOnlyDocumentTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        DocumentSchemas.Replace(document, schema =>
        {
            if (schema is OpenApiSchema concrete && TryTakeReadOnly(concrete, out var names))
            {
                foreach (var name in names)
                {
                    MakeReadOnly(concrete, name);
                }
            }

            return schema;
        });

        return Task.CompletedTask;
    }

    /// <summary>
    /// Reads and removes the marker <see cref="ReadOnlySchemaTransformer"/> left; false when there is none.
    /// </summary>
    private static bool TryTakeReadOnly(OpenApiSchema schema, out string[] names)
    {
        names = [];

        if (schema.Extensions?.TryGetValue(ReadOnlySchemaTransformer.Marker, out var marker) != true
            || marker is not JsonNodeExtension { Node: JsonArray members })
        {
            return false;
        }

        schema.Extensions.Remove(ReadOnlySchemaTransformer.Marker);
        names = [.. members.Select(member => member!.GetValue<string>())];

        return true;
    }

    private static void MakeReadOnly(OpenApiSchema schema, string name)
    {
        if (schema.Properties?.TryGetValue(name, out var member) != true)
        {
            return;
        }

        if (member is OpenApiSchema concrete)
        {
            concrete.ReadOnly = true;
        }
        else
        {
            // OpenAPI 3.0 ignores anything written beside a reference.
            schema.Properties[name] = new OpenApiSchema { ReadOnly = true, AllOf = [member!] };
        }
    }
}
