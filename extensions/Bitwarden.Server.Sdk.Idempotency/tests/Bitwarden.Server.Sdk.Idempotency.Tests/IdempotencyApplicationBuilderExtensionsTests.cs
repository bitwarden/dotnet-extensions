using System.Net;
using System.Security.Claims;
using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SecurityClaim = System.Security.Claims.Claim;

namespace Bitwarden.Server.Sdk.Idempotency.Tests;

/// <summary>
/// The middleware in a host, built from what <c>AddIdempotencyKeys</c> registers, over a mapped operation.
/// </summary>
public sealed class IdempotencyApplicationBuilderExtensionsTests
{
    [Fact]
    public async Task AKeyedWriteSentTwice_RunsOnceAndIsReplayed()
    {
        var runs = 0;
        using var host = await new HostBuilder()
            .ConfigureWebHost(web => web
                .UseTestServer()
                .ConfigureServices((context, services) =>
                {
                    services.AddRouting();
                    services.AddSingleton<IServiceIdentity>(new WidgetService());
                    services.AddIdempotencyKeys(context.Configuration);
                })
                .Configure(app =>
                {
                    app.UseRouting();
                    app.Use((http, next) =>
                    {
                        http.User = new ClaimsPrincipal(new ClaimsIdentity(
                            [new SecurityClaim(InternalCaller.ClientClaim, "internal.gadget-service")], "Bearer"));
                        return next(http);
                    });
                    app.UseIdempotencyKeys();
                    app.UseEndpoints(endpoints => endpoints.MapPost(
                        "/api/v1/widgets",
                        [AcceptsIdempotencyKey] () =>
                        {
                            var run = Interlocked.Increment(ref runs);
                            return Results.Created($"/api/v1/widgets/{run}", new CreatedWidget(run.ToString()));
                        }));
                }))
            .StartAsync(TestContext.Current.CancellationToken);
        using var client = host.GetTestClient();

        using var first = await SendAsync(client);
        using var repeat = await SendAsync(client);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.False(first.Headers.Contains(IdempotencyKeys.ReplayedHeader));
        Assert.Equal(HttpStatusCode.Created, repeat.StatusCode);
        Assert.Equal(["true"], repeat.Headers.GetValues(IdempotencyKeys.ReplayedHeader));
        Assert.Equal("/api/v1/widgets/1", repeat.Headers.Location?.OriginalString);
        Assert.Equal("{\"id\":\"1\"}", await repeat.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(1, runs);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/widgets") { Content = new StringContent("{}") };
        request.Headers.Add(IdempotencyKeys.Header, "key-1");
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private sealed record CreatedWidget(string Id);

    private sealed class WidgetService : IServiceIdentity
    {
        public string Name => "widget-service";

        public string Title => "Widget Service";
    }
}
