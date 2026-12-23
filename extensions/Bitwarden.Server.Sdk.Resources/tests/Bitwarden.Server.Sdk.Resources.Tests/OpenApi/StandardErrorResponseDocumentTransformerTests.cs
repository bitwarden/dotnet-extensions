using Bitwarden.Server.Sdk.Resources.OpenApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class StandardErrorResponseDocumentTransformerTests
{
    [Fact]
    public async Task TransformAsync_EveryOperation_HasADefaultErrorResponse()
    {
        var document = await OpenApiDocuments.Generate(
            options => options.AddDocumentTransformer<StandardErrorResponseDocumentTransformer>(),
            app =>
            {
                app.MapGet("a", () => string.Empty);
                app.MapPost("a", () => string.Empty);
                app.MapGet("b", () => string.Empty);
            });

        var operations = document.Paths.Values.SelectMany(path => path.Operations!.Values).ToArray();
        Assert.Equal(3, operations.Length);
        Assert.All(operations, operation =>
        {
            Assert.Equal(["200", "default"], operation.Responses!.Keys);

            var response = operation.Responses["default"];
            Assert.Equal("The request did not succeed. The body describes why.", response.Description);
            Assert.Equal("ErrorResponse", Reference(Assert.Single(response.Content!, media => media.Key == "application/json").Value.Schema));
        });
    }

    [Fact]
    public async Task TransformAsync_ErrorSchemas_AreNamedAndReferredTo()
    {
        var document = await OpenApiDocuments.Generate(
            options => options.AddDocumentTransformer<StandardErrorResponseDocumentTransformer>(),
            app => app.MapGet("a", () => string.Empty));

        var schemas = document.Components!.Schemas!;
        Assert.Equal(["Error", "ErrorResponse", "ErrorSource"], schemas.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("Error", Reference(schemas["ErrorResponse"].Properties!["errors"].Items));
        Assert.Equal("ErrorSource", Reference(schemas["Error"].Properties!["source"]));
    }

    [Fact]
    public async Task TransformAsync_EndpointThatDeclaresTheErrorResponse_SharesItsSchemas()
    {
        var document = await OpenApiDocuments.Generate(
            options => options.AddDocumentTransformer<StandardErrorResponseDocumentTransformer>(),
            app => app.MapGet("a", Errors.ErrorResponse () => null!));

        Assert.Equal(["Error", "ErrorResponse", "ErrorSource"], document.Components!.Schemas!.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task TransformAsync_ServiceWithItsOwnErrorType_IsRefused()
    {
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => OpenApiDocuments.Generate(
            options => options.AddDocumentTransformer<StandardErrorResponseDocumentTransformer>(),
            app => app.MapGet("a", Error () => null!)));

        Assert.Equal(
            "The OpenAPI document publishes an error as 'Error', but the service has a type of its own published under that name. "
            + "Rename the service's type.",
            actual.Message);
    }

    [Fact]
    public async Task TransformAsync_NoPaths_IsLeftAlone()
    {
        var document = new OpenApiDocument { Paths = null! };

        await OpenApiDocuments.Transform(new StandardErrorResponseDocumentTransformer(), document);

        Assert.Null(document.Components);
    }

    public sealed record Error(int Reading, double Margin);

    private static string? Reference(IOpenApiSchema? schema) => Assert.IsType<OpenApiSchemaReference>(schema).Reference.Id;
}
