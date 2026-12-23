using System.Text.Json.Nodes;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Publishes the <c>sort</c> parameter, the fields it accepts, and the order used without it.
/// </summary>
/// <remarks>
/// XML comments are matched to parameters by name in operation transformers, which all run before document
/// transformers, and a parameter renamed any earlier loses its description.
/// </remarks>
internal sealed class SortingDocumentTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        foreach (var (description, operation) in DocumentOperations.Described(document, context))
        {
            if (operation.Parameters is null)
            {
                continue;
            }

            var declared = description.ActionDescriptor.Parameters
                .Where(parameter => parameter.ParameterType == typeof(Sort))
                .Select(parameter => parameter.Name)
                .ToArray();

            if (declared.Length == 0)
            {
                continue;
            }

            var resource = SortableFields.ResourceOf(
                OperationMethods.Of(description.ActionDescriptor)?.ReturnType ?? typeof(void));

            var fields = resource is null ? [] : SortableFields.Of(resource);

            for (var parameterIndex = 0; parameterIndex < operation.Parameters.Count; parameterIndex++)
            {
                var parameter = operation.Parameters[parameterIndex];

                if (parameter.Name is { } name && declared.Contains(name, StringComparer.Ordinal))
                {
                    operation.Parameters[parameterIndex] = Published(parameter, fields);
                }
            }
        }

        return Task.CompletedTask;
    }

    private static OpenApiParameter Published(IOpenApiParameter declared, IReadOnlyList<SortableField> fields)
    {
        var defaultField = fields.SingleOrDefault(field => field.Default);
        var defaultSort = defaultField is null ? null : new SortBy(defaultField.Name, defaultField.Direction).ToString();

        return new OpenApiParameter
        {
            Name = Sort.Parameter,
            In = ParameterLocation.Query,
            Required = declared.Required,
            Description = Describe(declared.Description, fields, defaultSort),
            Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Default = defaultSort is null ? null : JsonValue.Create(defaultSort),
            },
        };
    }

    /// <summary>
    /// The author's own text, then the sort syntax, the fields and the default.
    /// </summary>
    private static string Describe(string? authored, IReadOnlyList<SortableField> fields, string? defaultSort)
    {
        if (fields.Count == 0)
        {
            return string.IsNullOrWhiteSpace(authored)
                ? "This collection cannot be sorted."
                : authored;
        }

        var sentences = new List<string>();

        if (!string.IsNullOrWhiteSpace(authored))
        {
            sentences.Add(authored.TrimEnd());
        }

        sentences.Add(
            "Comma-delimited, in order of precedence; prefix a field with `-` to sort it descending.");

        sentences.Add(
            $"Sortable fields: {string.Join(", ", fields.Select(field => $"`{field.Name}`"))}.");

        if (defaultSort is not null)
        {
            sentences.Add($"Defaults to `{defaultSort}`.");
        }

        return string.Join(' ', sentences);
    }
}
