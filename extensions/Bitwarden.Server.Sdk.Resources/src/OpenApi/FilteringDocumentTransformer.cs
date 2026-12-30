using System.Text.Json.Nodes;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Publishes each filter as <c>filter[name]</c>, with the schema of the value a caller sends.
/// </summary>
/// <remarks>
/// XML comments are matched to parameters by name in operation transformers, which all run before document
/// transformers, and a filter renamed any earlier loses its description.
/// </remarks>
internal sealed class FilteringDocumentTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        foreach (var (description, operation) in DocumentOperations.Described(document, context))
        {
            Rename(operation, description);
        }

        return Task.CompletedTask;
    }

    private static void Rename(OpenApiOperation operation, ApiDescription description)
    {
        if (operation.Parameters is null)
        {
            return;
        }

        var filters = description.ActionDescriptor.Parameters
            .Select(parameter => (parameter.Name, Shape: FilterShape.Of(parameter.ParameterType)))
            .Where(candidate => candidate.Shape is not null)
            .ToDictionary(candidate => candidate.Name, candidate => candidate.Shape!.Value, StringComparer.Ordinal);

        if (filters.Count == 0)
        {
            return;
        }

        for (var parameterIndex = 0; parameterIndex < operation.Parameters.Count; parameterIndex++)
        {
            var declared = operation.Parameters[parameterIndex];

            if (declared.Name is not { } name || !filters.TryGetValue(name, out var shape))
            {
                continue;
            }

            if (shape.Range)
            {
                operation.Parameters[parameterIndex] = Range(name, declared, Element(shape.Element));
                continue;
            }

            var element = Element(shape.Element);

            // OpenAPI cannot say that a list may be both repeated and comma-delimited, so the description does.
            var text = shape.Many
                ? Append(declared.Description, "May be repeated, comma-delimited, or both.")
                : declared.Description;

            operation.Parameters[parameterIndex] = new OpenApiParameter
            {
                Name = $"filter[{name}]",
                In = ParameterLocation.Query,
                Required = declared.Required,
                Description = text,
                Schema = shape.Many
                    ? new OpenApiSchema { Type = JsonSchemaType.Array, Items = element }
                    : element,
            };
        }
    }

    /// <summary>
    /// A range as a string with a pattern, described in words: OpenAPI has no notation for an interval.
    /// </summary>
    private static OpenApiParameter Range(string name, IOpenApiParameter declared, OpenApiSchema bound)
    {
        var syntax = "A range: [ or ( to include or exclude the lower bound, then the two bounds "
            + $"separated by a comma, then ] or ) for the upper. Each bound is {Kind(bound)}, or * for no "
            + $"limit{Example(bound)}.";

        return new OpenApiParameter
        {
            Name = $"filter[{name}]",
            In = ParameterLocation.Query,
            Required = declared.Required,
            Description = Append(declared.Description, syntax),
            Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Pattern = @"^[\[(].+,.+[\])]$",
            },
        };
    }

    /// <summary>
    /// What a bound is, in words.
    /// </summary>
    private static string Kind(OpenApiSchema bound) => bound switch
    {
        { Format: "uuid" } => "a UUID",
        { Type: JsonSchemaType.String, Format: { } format } => FilterBinding.WithArticle(format),
        _ => FilterBinding.WithArticle(bound.Type.ToString()!.ToLowerInvariant()),
    };

    /// <summary>
    /// A clause giving a range of the bound's type and its meaning, or empty for a type with no example.
    /// </summary>
    private static string Example(OpenApiSchema bound) => bound switch
    {
        { Format: "date-time" } => ", so [2000-01-01T00:00:00Z,2001-01-01T00:00:00Z) is the year 2000",
        { Format: "date" } => ", so [2000-01-01,2001-01-01) is the year 2000",
        { Type: JsonSchemaType.Integer or JsonSchemaType.Number } => ", so [3,10) is 3 or more and less than 10",
        _ => string.Empty,
    };

    /// <summary>
    /// The author's own text, if any, then the package's.
    /// </summary>
    internal static string Append(string? authored, string text) =>
        string.IsNullOrEmpty(authored) ? text : $"{authored} {text}";

    private static OpenApiSchema Element(Type type)
    {
        if (type == typeof(DateTimeOffset) || type == typeof(DateTime))
        {
            return new OpenApiSchema { Type = JsonSchemaType.String, Format = "date-time" };
        }

        if (type == typeof(DateOnly))
        {
            return new OpenApiSchema { Type = JsonSchemaType.String, Format = "date" };
        }

        if (type.IsEnum)
        {
            return new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum = [.. EnumValues.Of(type).Select(value => (JsonNode)JsonValue.Create(value))],
            };
        }

        if (type == typeof(Guid))
        {
            return new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" };
        }

        if (type == typeof(bool))
        {
            return new OpenApiSchema { Type = JsonSchemaType.Boolean };
        }

        if (type == typeof(int) || type == typeof(long))
        {
            return new OpenApiSchema
            {
                Type = JsonSchemaType.Integer,
                Format = type == typeof(int) ? "int32" : "int64",
            };
        }

        if (type == typeof(short) || type == typeof(ushort) || type == typeof(byte) || type == typeof(sbyte)
            || type == typeof(uint) || type == typeof(ulong))
        {
            return new OpenApiSchema { Type = JsonSchemaType.Integer };
        }

        if (type == typeof(decimal) || type == typeof(double) || type == typeof(float))
        {
            return new OpenApiSchema { Type = JsonSchemaType.Number };
        }

        return new OpenApiSchema { Type = JsonSchemaType.String };
    }
}
