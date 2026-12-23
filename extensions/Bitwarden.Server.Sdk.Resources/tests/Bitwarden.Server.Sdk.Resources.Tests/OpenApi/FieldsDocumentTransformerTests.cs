using System.Text.Json.Serialization;
using Bitwarden.Server.Sdk.Resources.OpenApi;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class FieldsDocumentTransformerTests
{
    private const string Syntax =
        "A sparse fieldset: the attributes to return, comma separated. Every attribute when omitted. Any other attribute is left "
        + "out of the response, even one its schema requires. "
        + "One of: createdAt, createdBy, deletedAt, deletedBy, label, updatedAt, updatedBy, version.";

    [Theory]
    [InlineData(nameof(Handlers.GetGizmo), "fields")]
    [InlineData(nameof(Handlers.GetGizmoShowing), "shown")]
    [InlineData(nameof(Handlers.GetGizmoShowing), "fields")]
    [InlineData(nameof(Handlers.GetGizmoMaybe), "some")]
    public async Task TransformAsync_Fields_IsOneOptionalQueryStringNamingTheAttributes(string handler, string generated)
    {
        var parameters = await Transform(handler, [new() { Name = "id" }, new() { Name = generated, Required = true }]);

        Assert.Equal(["id", "fields"], parameters!.Select(parameter => parameter.Name));
        Assert.Equal(ParameterLocation.Query, parameters![1].In);
        Assert.False(parameters[1].Required);
        Assert.Equal(JsonSchemaType.String, parameters[1].Schema!.Type);
        Assert.Equal(Syntax, parameters[1].Description);
    }

    [Theory]
    [InlineData("fields")]
    [InlineData("shown")]
    public async Task TransformAsync_AuthorsDescription_Leads(string generated)
    {
        var parameters = await Transform(nameof(Handlers.GetGizmoShowing), [new() { Name = generated, Description = "What to show." }]);

        Assert.Equal($"What to show. {Syntax}", Assert.Single(parameters!).Description);
    }

    [Fact]
    public async Task TransformAsync_NoParameters_GetsTheFieldset()
    {
        var parameters = await Transform(nameof(Handlers.GetGizmo), parameters: null);

        Assert.Equal(["fields"], parameters!.Select(parameter => parameter.Name));
    }

    [Fact]
    public async Task TransformAsync_NoFieldset_IsLeftAlone()
    {
        var parameters = await Transform(nameof(Handlers.DeleteGizmo), [new() { Name = "id" }, new() { Name = "fields" }]);

        Assert.Equal(["id", "fields"], parameters!.Select(parameter => parameter.Name));
        Assert.Null(parameters![1].Description);
    }

    [Fact]
    public async Task TransformAsync_OperationNotInTheDocument_IsSkipped()
    {
        var parameters = await Transform(nameof(Handlers.GetGizmo), [new() { Name = "fields" }], path: "api/v1/elsewhere");

        Assert.Null(Assert.Single(parameters!).Description);
    }

    private static async Task<IList<IOpenApiParameter>?> Transform(
        string handler, OpenApiParameter[]? parameters, string path = OpenApiDocuments.Path)
    {
        var operation = new OpenApiOperation { Parameters = parameters };

        await OpenApiDocuments.Transform(
            new FieldsDocumentTransformer(),
            OpenApiDocuments.With(operation),
            OpenApiDocuments.Describe(typeof(Handlers).GetMethod(handler)!, path: path));

        return operation.Parameters;
    }

    public static class Handlers
    {
        public static void GetGizmo(string id, Fields<Gizmo> fields)
        {
        }

        public static void GetGizmoShowing(string id, Fields<Gizmo> shown)
        {
        }

        public static void GetGizmoMaybe(string id, Fields<Gizmo>? some)
        {
        }

        public static void DeleteGizmo(string id)
        {
        }
    }

    public sealed record Gizmo : Resource
    {
        public string? Label { get; init; }

        [JsonIgnore]
        public string? Internal { get; init; }
    }
}
