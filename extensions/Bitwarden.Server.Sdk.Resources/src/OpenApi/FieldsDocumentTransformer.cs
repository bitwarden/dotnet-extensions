using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Publishes an operation's <see cref="Fields{T}"/> as the <c>fields</c> query parameter, with the attributes it may
/// name.
/// </summary>
internal sealed class FieldsDocumentTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        foreach (var (description, operation) in DocumentOperations.Described(document, context))
        {
            var (declared, type) = description.ActionDescriptor.Parameters
                .Select(parameter => (parameter.Name, Type: Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType))
                .FirstOrDefault(parameter => parameter.Type is { IsGenericType: true } type
                    && type.GetGenericTypeDefinition() == typeof(Fields<>));

            if (type is null)
            {
                continue;
            }

            var name = InvalidFieldsException.Parameter;
            var attributes = ((IReadOnlySet<string>)type.GetProperty(nameof(Fields<Resource>.Attributes))!.GetValue(null)!)
                .Order(StringComparer.Ordinal);

            var generated = (operation.Parameters ?? []).Where(parameter => parameter.Name == declared || parameter.Name == name).ToArray();
            var authored = generated.Select(parameter => parameter.Description).FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));

            operation.Parameters = [.. (operation.Parameters ?? []).Except(generated)];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = name,
                In = ParameterLocation.Query,
                Required = false,
                Description = FilteringDocumentTransformer.Append(
                    authored,
                    "A sparse fieldset: the attributes to return, comma separated. Every attribute when omitted. Any other "
                    + "attribute is left out of the response, even one its schema requires. One of: "
                    + string.Join(", ", attributes) + "."),
                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
            });
        }

        return Task.CompletedTask;
    }
}
