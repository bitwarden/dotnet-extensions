using System.Reflection;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Bitwarden.Server.Sdk.Resources.OpenApi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

public sealed class StandardResponsesOperationTransformerTests
{
    [Theory]
    [InlineData(nameof(Handlers.Nothing))]
    [InlineData(nameof(Handlers.NothingLater))]
    [InlineData(nameof(Handlers.NothingSoon))]
    public async Task TransformAsync_ReturnsNothing_SucceedsWith204(string handler)
    {
        var operation = new OpenApiOperation { Responses = new OpenApiResponses { ["200"] = new OpenApiResponse() } };

        await Transform(operation, typeof(Handlers).GetMethod(handler));

        Assert.Equal(["204"], operation.Responses.Keys);
        Assert.Equal("The request succeeded. There is no response body.", operation.Responses["204"].Description);
    }

    [Fact]
    public async Task TransformAsync_MetadataWithOnlyAStatus_SucceedsWith204()
    {
        var operation = new OpenApiOperation { Responses = new OpenApiResponses { ["200"] = new OpenApiResponse() } };

        await Transform(
            operation, typeof(Handlers).GetMethod(nameof(Handlers.Nothing)), standard: true, new ProducesResponseTypeMetadata(200, typeof(void)));

        Assert.Equal(["204"], operation.Responses.Keys);
    }

    [Fact]
    public async Task TransformAsync_DeclaringOnlyAContentType_Keeps200()
    {
        var operation = new OpenApiOperation { Responses = new OpenApiResponses { ["200"] = new OpenApiResponse() } };

        await Transform(
            operation,
            typeof(Handlers).GetMethod(nameof(Handlers.Nothing)),
            standard: true,
            new ProducesResponseTypeMetadata(200, typeof(void), ["text/csv"]));

        Assert.Equal(["200"], operation.Responses.Keys);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, typeof(ProducesResponseTypeAttribute))]
    [InlineData(true, typeof(ProducesResponseTypeMetadata))]
    public async Task TransformAsync_NotStandardOrDeclaringItsResponse_Keeps200(bool standard, Type? declared)
    {
        object[] metadata = declared == typeof(ProducesResponseTypeAttribute) ? [new ProducesResponseTypeAttribute(200)]
            : declared == typeof(ProducesResponseTypeMetadata) ? [new ProducesResponseTypeMetadata(200, typeof(string))]
            : [];
        var ok = new OpenApiResponse();
        var operation = new OpenApiOperation { Responses = new OpenApiResponses { ["200"] = ok } };

        await Transform(operation, typeof(Handlers).GetMethod(nameof(Handlers.Nothing)), standard, metadata);

        Assert.Equal(["200"], operation.Responses.Keys);
        Assert.Same(ok, operation.Responses["200"]);
    }

    [Theory]
    [InlineData(nameof(Handlers.Something))]
    [InlineData(nameof(Handlers.Result))]
    public async Task TransformAsync_ReturnsAValue_Keeps200(string handler)
    {
        var ok = new OpenApiResponse();
        var operation = new OpenApiOperation { Responses = new OpenApiResponses { ["200"] = ok } };

        await Transform(operation, typeof(Handlers).GetMethod(handler));

        Assert.Equal(["200"], operation.Responses.Keys);
        Assert.Same(ok, operation.Responses["200"]);
    }

    [Fact]
    public async Task TransformAsync_ReturnsNothingWithAnotherSuccess_IsLeftAlone()
    {
        var operation = new OpenApiOperation { Responses = new OpenApiResponses { ["202"] = new OpenApiResponse() } };

        await Transform(operation, typeof(Handlers).GetMethod(nameof(Handlers.Nothing)));

        Assert.Equal(["202"], operation.Responses.Keys);
    }

    [Fact]
    public async Task TransformAsync_NoHandlerKnown_Keeps200()
    {
        var operation = new OpenApiOperation { Responses = new OpenApiResponses { ["200"] = new OpenApiResponse() } };

        await Transform(operation, handler: null);

        Assert.Equal(["200"], operation.Responses.Keys);
    }

    [Fact]
    public async Task TransformAsync_NoResponses_GetsAnEmptySet()
    {
        var operation = new OpenApiOperation();

        await Transform(operation, typeof(Handlers).GetMethod(nameof(Handlers.Nothing)));

        Assert.NotNull(operation.Responses);
        Assert.Empty(operation.Responses);
    }

    private static Task Transform(
        OpenApiOperation operation, MethodInfo? handler, bool standard = true, params object[] metadata) =>
        new StandardResponsesOperationTransformer().TransformAsync(operation, new OpenApiOperationTransformerContext
        {
            DocumentName = "v1",
            Description = new ApiDescription
            {
                ActionDescriptor = new ActionDescriptor { EndpointMetadata = Metadata(handler, standard, metadata) },
            },
            ApplicationServices = new ServiceCollection().BuildServiceProvider(),
        }, TestContext.Current.CancellationToken);

    private static List<object> Metadata(MethodInfo? handler, bool standard, object[] others)
    {
        List<object> metadata = [.. others];

        if (handler is not null)
        {
            metadata.Add(handler);
        }

        if (standard)
        {
            metadata.Add(StandardEndpointMetadata.Instance);
        }

        return metadata;
    }

    public static class Handlers
    {
        public static void Nothing()
        {
        }

        public static Task NothingLater() => Task.CompletedTask;

        public static ValueTask NothingSoon() => ValueTask.CompletedTask;

        public static IActionResult Result() => null!;

        public static Task<string> Something() => Task.FromResult("value");
    }
}
