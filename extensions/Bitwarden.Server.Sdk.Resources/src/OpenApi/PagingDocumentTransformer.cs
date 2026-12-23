using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Publishes <c>page[number]</c> and <c>page[size]</c> as bounded integers with their defaults, and
/// <c>page[after]</c> as an opaque string.
/// </summary>
/// <remarks>
/// The descriptions are fixed: XML comments are matched by published name, which these never share with their
/// C# parameters.
/// </remarks>
internal sealed class PagingDocumentTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        var sizes = SizeParameters(document, context);

        foreach (var operation in DocumentOperations.All(document))
        {
            if (operation.Parameters is null)
            {
                continue;
            }

            var size = sizes.GetValueOrDefault(operation);
            var maximum = MaximumPageSizeAttribute.Of(size);

            for (var parameterIndex = 0; parameterIndex < operation.Parameters.Count; parameterIndex++)
            {
                var parameter = operation.Parameters[parameterIndex];

                operation.Parameters[parameterIndex] = parameter.Name switch
                {
                    PageNumber.Parameter => Published(
                        parameter,
                        PageNumber.Parameter,
                        "Which page to return, from 1.",
                        minimum: 1,
                        maximum: null,
                        fallback: PageNumber.Default),

                    PageSize.Parameter => Published(
                        parameter,
                        PageSize.Parameter,
                        $"How many resources the page holds. Values above {maximum} are "
                        + $"treated as {maximum}.",
                        minimum: 1,
                        maximum: maximum,
                        fallback: PageBinding.DeclaredSize(size) ?? Page.DefaultSize),

                    PageAfter.Parameter => new OpenApiParameter
                    {
                        Name = PageAfter.Parameter,
                        In = ParameterLocation.Query,
                        Required = false,
                        Description = "Where the page starts: the cursor the previous page returned "
                            + "in meta.cursor, passed back unchanged. Omit it for the first page.",
                        Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                    },

                    _ => parameter,
                };
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Each operation's <see cref="PageSize"/> parameter, for those that take one.
    /// </summary>
    private static Dictionary<OpenApiOperation, ParameterInfo> SizeParameters(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context)
    {
        var sizes = new Dictionary<OpenApiOperation, ParameterInfo>();

        foreach (var (description, operation) in DocumentOperations.Described(document, context))
        {
            var size = description.ActionDescriptor.Parameters
                .OfType<IParameterInfoParameterDescriptor>()
                .Select(descriptor => descriptor.ParameterInfo)
                .FirstOrDefault(MaximumPageSizeAttribute.IsPageSize);

            if (size is not null)
            {
                sizes[operation] = size;
            }
        }

        return sizes;
    }

    /// <summary>
    /// The parameter as a bounded integer, with the default its signature gives or else <paramref name="fallback"/>,
    /// and never more than <paramref name="maximum"/>.
    /// </summary>
    private static OpenApiParameter Published(
        IOpenApiParameter declared,
        string name,
        string description,
        int minimum,
        int? maximum,
        int fallback)
    {
        var size = declared.Schema?.Default is JsonValue value && value.TryGetValue<int>(out var given) ? given : fallback;

        return new OpenApiParameter
        {
            Name = name,
            In = ParameterLocation.Query,
            Required = false,
            Description = description,
            Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.Integer,
                Format = "int32",
                Minimum = minimum.ToString(CultureInfo.InvariantCulture),
                Maximum = maximum?.ToString(CultureInfo.InvariantCulture),
                Default = JsonValue.Create(Math.Min(size, maximum ?? int.MaxValue)),
            },
        };
    }
}
