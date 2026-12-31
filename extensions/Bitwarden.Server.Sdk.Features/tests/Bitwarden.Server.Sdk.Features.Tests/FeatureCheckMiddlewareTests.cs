using System.Net;
using System.Net.Http.Json;
using Bitwarden.Server.Sdk.Features;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Bitwarden.Server.Sdk.UnitTests.Features;

public class FeatureCheckMiddlewareTests
{
    [Fact]
    public async Task NoEndpointInvokesPipeline()
    {
        bool pipelineInvoked = false;
        var middleware = new FeatureCheckMiddleware(hc =>
        {
            pipelineInvoked = true;
            return Task.CompletedTask;
        }, NullLogger<FeatureCheckMiddleware>.Instance, Options.Create(new FeatureCheckOptions()));

        var httpContext = new DefaultHttpContext();
        httpContext.SetEndpoint(null);

        await middleware.Invoke(httpContext);

        Assert.True(pipelineInvoked);
    }

    [Fact]
    public async Task NoFeatureMetadata_DoesNotResolveFeatureService()
    {
        var pipelineInvoked = false;
        var middleware = new FeatureCheckMiddleware(hc =>
        {
            pipelineInvoked = true;
            return Task.CompletedTask;
        }, NullLogger<FeatureCheckMiddleware>.Instance, Options.Create(new FeatureCheckOptions()));

        var featureServiceResolved = false;
        var httpContext = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddTransient(_ =>
                {
                    featureServiceResolved = true;
                    return Substitute.For<IFeatureService>();
                })
                .BuildServiceProvider(),
        };
        httpContext.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(), "TestEndpoint"));

        await middleware.Invoke(httpContext);

        Assert.True(pipelineInvoked);
        Assert.False(featureServiceResolved);
    }

    public static IEnumerable<object[]> HasMetadataData()
    {
        yield return Row([new RequireFeatureAttribute("configured-true")], StatusCodes.Status200OK);
        yield return Row([new RequireFeatureAttribute("configured-false")], StatusCodes.Status404NotFound);
        yield return Row([new RequireFeatureAttribute("configured-true"), new RequireFeatureAttribute("configured-false")], StatusCodes.Status404NotFound);
        yield return Row([new RequireFeatureAttribute("configured-true"), new RequireFeatureAttribute("configured-true")], StatusCodes.Status200OK);
        yield return Row([new RequireFeatureAttribute("configured-false"), new RequireFeatureAttribute("configured-false")], StatusCodes.Status404NotFound);
        yield return Row([], StatusCodes.Status200OK);
        yield return Row([new RequireFeatureAttribute("not-configured")], StatusCodes.Status404NotFound);

        static object[] Row(IFeatureMetadata[] featureMetadata, int expectedStatusCode)
        {
            return [featureMetadata, expectedStatusCode];
        }
    }

    [Theory]
    [MemberData(nameof(HasMetadataData))]
    public async Task HasMetadata_AllMustBeTrue(object[] metadata, int expectedStatusCode)
    {
        var middleware = new FeatureCheckMiddleware(hc =>
        {
            hc.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        }, NullLogger<FeatureCheckMiddleware>.Instance, Options.Create(new FeatureCheckOptions()));

        var featureService = Substitute.For<IFeatureService>();

        featureService.IsEnabled(Arg.Any<string>()).Returns(false);
        featureService.IsEnabled("configured-true").Returns(true);
        featureService.IsEnabled("configured-false").Returns(false);

        var context = GetContext(featureService, metadata);

        await middleware.Invoke(context);

        Assert.Equal(expectedStatusCode, context.Response.StatusCode);
    }

    [Fact]
    public async Task FailedCheck_ReturnsProblemDetails()
    {
        using var host = CreateHost();

        await host.StartAsync(TestContext.Current.CancellationToken);

        var server = host.GetTestServer();
        var client = server.CreateClient();

        var response = await client.GetAsync("/require-feature", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(problemDetails);
        Assert.Equal("Resource not found.", problemDetails.Title);
    }

    [Fact]
    public async Task FailedCheck_CustomHandler()
    {
        using var host = CreateHost(services =>
        {
            services.Configure<FeatureCheckOptions>(options =>
            {
                options.OnFeatureCheckFailed = async (context) =>
                {
                    context.HttpContext.Response.StatusCode = StatusCodes.Status418ImATeapot;
                    await context.HttpContext.Response.WriteAsync("Custom!");
                };
            });
        });

        await host.StartAsync(TestContext.Current.CancellationToken);

        var client = host.GetTestClient();
        var response = await client.GetAsync("/require-feature", TestContext.Current.CancellationToken);
        Assert.Equal(418, (int)response.StatusCode);
        Assert.Equal("Custom!", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task NoCheck_CallsEndpoint()
    {
        using var host = CreateHost();

        await host.StartAsync(TestContext.Current.CancellationToken);

        var server = host.GetTestServer();
        var client = server.CreateClient();

        var response = await client.GetAsync("/no-feature-requirement", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var successResponse = await response.Content.ReadFromJsonAsync<SuccessResponse>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(successResponse);
        Assert.True(successResponse.Success);
    }

    [Fact]
    public async Task SuccessfulCheck_CallsEndpoint()
    {
        using var host = CreateHost(services =>
        {
            services.AddFeatureFlagValues(
                [
                    KeyValuePair.Create("my-feature", "true"),
                ]
            );
        });

        await host.StartAsync(TestContext.Current.CancellationToken);

        var server = host.GetTestServer();
        var client = server.CreateClient();

        var response = await client.GetAsync("/require-feature", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var successResponse = await response.Content.ReadFromJsonAsync<SuccessResponse>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(successResponse);
        Assert.True(successResponse.Success);
    }

    private static DefaultHttpContext GetContext(IFeatureService featureService, params object[] metadata)
    {
        var httpContext = new DefaultHttpContext();

        var services = new ServiceCollection();
        services.AddSingleton(featureService);
        services.AddSingleton(Substitute.For<IHostEnvironment>());
        services.AddSingleton(Substitute.For<IProblemDetailsService>());
        services.AddLogging();

        httpContext.RequestServices = services.BuildServiceProvider();
        httpContext.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(metadata), "TestEndpoint"));
        return httpContext;
    }

    record SuccessResponse(bool Success = true);

    private static IHost CreateHost(Action<IServiceCollection>? configureServices = null)
    {
        return new HostBuilder()
            .UseEnvironment("Development") // To get easier to read logs
            .ConfigureWebHost((webHostBuilder) =>
            {
                webHostBuilder
                    .UseTestServer()
                    .ConfigureServices((context, services) =>
                    {
                        services.AddRouting();

                        services.AddFeatureFlagServices();

                        configureServices?.Invoke(services);
                    })
                    .Configure(app =>
                    {
                        app.UseRouting();

                        app.UseFeatureFlagChecks();

                        app.UseEndpoints(endpoints =>
                        {
                            endpoints.MapGet("/require-feature", () => new SuccessResponse())
                                .RequireFeature("my-feature");

                            endpoints.MapGet("/no-feature-requirement", () => new SuccessResponse());
                        });
                    });
            })
            .Build();
    }
}
