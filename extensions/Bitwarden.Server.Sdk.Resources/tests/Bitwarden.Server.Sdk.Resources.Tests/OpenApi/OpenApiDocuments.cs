using System.Reflection;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Bitwarden.Server.Sdk.Resources.Tests.OpenApi;

internal static class OpenApiDocuments
{
    public const string Path = "api/v1/widgets";

    public static OpenApiDocument With(OpenApiOperation operation, HttpMethod? verb = null) => new()
    {
        Paths = new OpenApiPaths
        {
            ["/" + Path] = new OpenApiPathItem
            {
                Operations = new Dictionary<HttpMethod, OpenApiOperation> { [verb ?? HttpMethod.Get] = operation },
            },
        },
    };

    public static ApiDescription Describe(MethodInfo handler, HttpMethod? verb = null, string path = Path) => new()
    {
        HttpMethod = (verb ?? HttpMethod.Get).Method,
        RelativePath = path,
        ActionDescriptor = new ActionDescriptor
        {
            EndpointMetadata = [.. handler.GetCustomAttributes(inherit: true), handler],
            Parameters = [.. handler.GetParameters().Select(ParameterDescriptor (parameter) => new HandlerParameterDescriptor
            {
                Name = parameter.Name!,
                ParameterType = parameter.ParameterType,
                ParameterInfo = parameter,
                BindingInfo = BindingInfo.GetBindingInfo(parameter.GetCustomAttributes()),
            })],
        },
    };

    public static Task Transform(IOpenApiDocumentTransformer transformer, OpenApiDocument document, params ApiDescription[] descriptions) =>
        transformer.TransformAsync(document, new OpenApiDocumentTransformerContext
        {
            DocumentName = "v1",
            DescriptionGroups = [new ApiDescriptionGroup("v1", descriptions)],
            ApplicationServices = new ServiceCollection().BuildServiceProvider(),
        }, TestContext.Current.CancellationToken);

    public static async Task<OpenApiDocument> Generate(Action<OpenApiOptions> configure, Action<WebApplication> map, Action<IServiceCollection>? configureServices = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddOpenApi("v1", configure);
        configureServices?.Invoke(builder.Services);

        await using var app = builder.Build();
        map(app);

        // The document lists no endpoints until the host has started.
        await app.StartAsync(TestContext.Current.CancellationToken);

        return await app.Services.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1")
            .GetOpenApiDocumentAsync(TestContext.Current.CancellationToken);
    }
}
