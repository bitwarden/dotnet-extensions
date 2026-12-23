using System.Diagnostics;
using System.Text.Json;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Resources.Tests;

/// <summary>
/// The standard errors as a host wires them: a fault and a bare status are both answered with the
/// standard error document, never the framework's problem document.
/// </summary>
public sealed class StandardErrorsPipelineTests
{
    [Fact]
    public async Task UnhandledException_AnsweredWithTheStandardDocument()
    {
        var (status, contentType, body) = await Send(_ => throw new InvalidOperationException("Row 42 is corrupt."));

        Assert.Equal(StatusCodes.Status500InternalServerError, status);
        Assert.StartsWith("application/json", contentType, StringComparison.Ordinal);
        var error = Assert.Single(body.GetProperty("errors").EnumerateArray());
        Assert.Equal(ErrorCodes.InternalError, error.GetProperty("code").GetString());
        Assert.Equal(ErrorDetails.InternalError, error.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task BareNotFound_AnsweredWithTheStandardDocument()
    {
        var (status, contentType, body) = await Send(context =>
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        });

        Assert.Equal(StatusCodes.Status404NotFound, status);
        Assert.StartsWith("application/json", contentType, StringComparison.Ordinal);
        var error = Assert.Single(body.GetProperty("errors").EnumerateArray());
        Assert.Equal(ErrorCodes.NotFound, error.GetProperty("code").GetString());
        Assert.Equal(ErrorDetails.NoSuchRoute, error.GetProperty("detail").GetString());
    }

    private static async Task<(int Status, string? ContentType, JsonElement Body)> Send(RequestDelegate endpoint)
    {
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddMetrics()
            .AddSingleton(new DiagnosticListener("Microsoft.AspNetCore"))
            .AddProblemDetails()
            .AddStandardErrors()
            .BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        app.UseExceptionHandler();
        app.UseStandardStatusCodePages();
        app.Run(endpoint);
        var context = new DefaultHttpContext { RequestServices = services };
        context.Response.Body = new MemoryStream();

        await app.Build()(context);

        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: TestContext.Current.CancellationToken);

        return (context.Response.StatusCode, context.Response.ContentType, document.RootElement.Clone());
    }
}
