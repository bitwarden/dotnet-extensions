using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.OpenApi;

/// <summary>
/// Publishes the maximum length each string member declares, and the default one of a resource's strings that
/// declare none.
/// </summary>
internal sealed class DefaultStringLengthSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (schema.Properties is null)
        {
            return Task.CompletedTask;
        }

        var type = context.JsonTypeInfo.Type;
        var isResource = typeof(Resource).IsAssignableFrom(type);

        foreach (var member in context.JsonTypeInfo.Properties)
        {
            var isResourceIdentifier = isResource && member.Name is ResourceEnvelope.Id or ResourceEnvelope.Type;

            if (isResourceIdentifier
                || member.PropertyType != typeof(string)
                || member.AttributeProvider is not PropertyInfo property
                || !schema.Properties.TryGetValue(member.Name, out var published)
                || published is not OpenApiSchema concrete)
            {
                continue;
            }

            if (MaxLengthOf(AsMemberOf(type, property), isResource) is { } maximum)
            {
                concrete.MaxLength = Math.Min(maximum, concrete.MaxLength ?? maximum);
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// The longest value the member accepts, or null when nothing limits it.
    /// </summary>
    private static int? MaxLengthOf(PropertyInfo property, bool isResource)
    {
        var attributes = ModelValidation.AttributesOf(property);
        var declared = attributes
            .Select(attribute => attribute switch
            {
                StringLengthAttribute length => length.MaximumLength,
                MaxLengthAttribute { Length: > 0 } length => length.Length,
                LengthAttribute length => length.MaximumLength,
                EncryptedAttribute encrypted => encrypted.MaxLength,
                _ => (int?)null,
            })
            .Min();

        return isResource && !attributes.Any(ModelValidation.ReplacesDefaultMaxLength)
            ? Math.Min(ModelValidation.DefaultStringMaxLength, declared ?? int.MaxValue)
            : declared;
    }

    /// <summary>
    /// The property as reflected from the type, whose own constructor may set one that a base type declares.
    /// </summary>
    private static PropertyInfo AsMemberOf(Type type, PropertyInfo property) =>
        type.GetProperties().FirstOrDefault(property.HasSameMetadataDefinitionAs) ?? property;
}
