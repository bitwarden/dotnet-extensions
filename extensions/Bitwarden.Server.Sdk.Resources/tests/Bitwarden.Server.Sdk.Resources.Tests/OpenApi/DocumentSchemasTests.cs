using Bitwarden.Server.Sdk.Resources.OpenApi;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class DocumentSchemasTests
{
    public static TheoryData<string, Func<OpenApiDocument, IOpenApiSchema, Func<IOpenApiSchema?>>> Places => new()
    {
        { "component", (document, schema) => Component(document, new() { ["Old"] = schema }, schemas => schemas["Old"]) },
        { "property", (document, schema) => In(document, new() { Properties = Named(schema) }, holder => holder.Properties!["old"]) },
        { "pattern property", (document, schema) => In(document, new() { PatternProperties = Named(schema) }, holder => holder.PatternProperties!["old"]) },
        { "allOf", (document, schema) => In(document, new() { AllOf = [schema] }, holder => holder.AllOf![0]) },
        { "anyOf", (document, schema) => In(document, new() { AnyOf = [schema] }, holder => holder.AnyOf![0]) },
        { "oneOf", (document, schema) => In(document, new() { OneOf = [schema] }, holder => holder.OneOf![0]) },
        { "items", (document, schema) => In(document, new() { Items = schema }, holder => holder.Items) },
        { "additional properties", (document, schema) => In(document, new() { AdditionalProperties = schema }, holder => holder.AdditionalProperties) },
        { "not", (document, schema) => In(document, new() { Not = schema }, holder => holder.Not) },
        {
            "parameter", (document, schema) =>
            {
                var parameter = new OpenApiParameter { Schema = schema };
                Operation(document).Parameters = [parameter];
                return () => parameter.Schema;
            }
        },
        {
            "parameter content", (document, schema) =>
            {
                var media = new OpenApiMediaType { Schema = schema };
                Operation(document).Parameters = [new OpenApiParameter { Content = Json(media) }];
                return () => media.Schema;
            }
        },
        {
            "request body", (document, schema) =>
            {
                var media = new OpenApiMediaType { Schema = schema };
                Operation(document).RequestBody = new OpenApiRequestBody { Content = Json(media) };
                return () => media.Schema;
            }
        },
        {
            "response", (document, schema) =>
            {
                var media = new OpenApiMediaType { Schema = schema };
                Operation(document).Responses = new OpenApiResponses { ["200"] = new OpenApiResponse { Content = Json(media) } };
                return () => media.Schema;
            }
        },
        {
            "response header", (document, schema) =>
            {
                var header = new OpenApiHeader { Schema = schema };
                Operation(document).Responses = new OpenApiResponses
                {
                    ["200"] = new OpenApiResponse { Headers = new Dictionary<string, IOpenApiHeader> { ["Location"] = header } },
                };
                return () => header.Schema;
            }
        },
    };

    [Theory]
    [MemberData(nameof(Places))]
    public void Replace_SchemaInEachPlace_Replaced(
        string place, Func<OpenApiDocument, IOpenApiSchema, Func<IOpenApiSchema?>> put)
    {
        var document = new OpenApiDocument();
        var old = new OpenApiSchema();
        var replacement = new OpenApiSchema();
        var read = put(document, old);

        DocumentSchemas.Replace(document, schema => ReferenceEquals(schema, old) ? replacement : schema);

        Assert.True(ReferenceEquals(replacement, read()), $"The schema in the {place} was not replaced.");
    }

    private static Func<IOpenApiSchema?> In(OpenApiDocument document, OpenApiSchema holder, Func<OpenApiSchema, IOpenApiSchema?> read) =>
        Component(document, new() { ["Holder"] = holder }, _ => read(holder));

    private static Func<IOpenApiSchema?> Component(
        OpenApiDocument document, Dictionary<string, IOpenApiSchema> schemas, Func<IDictionary<string, IOpenApiSchema>, IOpenApiSchema?> read)
    {
        document.Components = new OpenApiComponents { Schemas = schemas };
        return () => read(document.Components.Schemas);
    }

    private static Dictionary<string, IOpenApiSchema> Named(IOpenApiSchema schema) => new() { ["old"] = schema };

    private static Dictionary<string, OpenApiMediaType> Json(OpenApiMediaType media) => new() { ["application/json"] = media };

    private static OpenApiOperation Operation(OpenApiDocument document)
    {
        var operation = new OpenApiOperation();
        document.Paths = new OpenApiPaths
        {
            ["/widgets"] = new OpenApiPathItem { Operations = new Dictionary<HttpMethod, OpenApiOperation> { [HttpMethod.Get] = operation } },
        };
        return operation;
    }
}
