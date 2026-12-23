using System.Text.Json;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Resources.Tests;

/// <summary>
/// The standard error document written for a status that routing or content negotiation set
/// without a body.
/// </summary>
public sealed class StatusCodeErrorWriterTests
{
    [Fact]
    public async Task Write_MethodNotAllowed_NamesTheMethod()
    {
        var error = await Write(StatusCodes.Status405MethodNotAllowed, HttpMethods.Patch);

        Assert.Equal("405", error.GetProperty("status").GetString());
        Assert.Equal(ErrorCodes.MethodNotAllowed, error.GetProperty("code").GetString());
        Assert.Equal(ErrorTitles.MethodNotAllowed, error.GetProperty("title").GetString());
        Assert.Equal(ErrorDetails.MethodNotAllowed(HttpMethods.Patch), error.GetProperty("detail").GetString());
    }

    [Theory]
    [InlineData(StatusCodes.Status404NotFound, ErrorCodes.NotFound, ErrorTitles.NotFound, ErrorDetails.NoSuchRoute)]
    [InlineData(StatusCodes.Status401Unauthorized, ErrorCodes.Unauthenticated, ErrorTitles.Unauthenticated, ErrorDetails.Unauthenticated)]
    [InlineData(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, ErrorTitles.Forbidden, ErrorDetails.Forbidden)]
    [InlineData(StatusCodes.Status409Conflict, ErrorCodes.Conflict, ErrorTitles.Conflict, ErrorDetails.Conflict)]
    [InlineData(StatusCodes.Status501NotImplemented, ErrorCodes.NotImplemented, ErrorTitles.NotImplemented, ErrorDetails.NotImplemented)]
    [InlineData(StatusCodes.Status503ServiceUnavailable, ErrorCodes.ServiceUnavailable, ErrorTitles.ServiceUnavailable, "The service is unavailable. Try again later.")]
    [InlineData(StatusCodes.Status500InternalServerError, ErrorCodes.InternalError, ErrorTitles.InternalError, ErrorDetails.InternalError)]
    [InlineData(StatusCodes.Status502BadGateway, ErrorCodes.InternalError, ErrorTitles.InternalError, ErrorDetails.InternalError)]
    [InlineData(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, ErrorTitles.InvalidRequest, ErrorDetails.InvalidRequest)]
    [InlineData(StatusCodes.Status413PayloadTooLarge, ErrorCodes.InvalidRequest, ErrorTitles.InvalidRequest, ErrorDetails.InvalidRequest)]
    [InlineData(StatusCodes.Status406NotAcceptable, ErrorCodes.NotAcceptable, ErrorTitles.NotAcceptable, ErrorDetails.NotAcceptable)]
    [InlineData(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.UnsupportedMediaType, ErrorTitles.UnsupportedMediaType, ErrorDetails.UnsupportedMediaType)]
    public async Task Write_Status_DescribedByItsOwnCode(int status, string code, string title, string detail)
    {
        var error = await Write(status, HttpMethods.Get);

        Assert.Equal(status.ToString(System.Globalization.CultureInfo.InvariantCulture), error.GetProperty("status").GetString());
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Equal(title, error.GetProperty("title").GetString());
        Assert.Equal(detail, error.GetProperty("detail").GetString());
    }

    [Theory]
    [InlineData(StatusCodes.Status500InternalServerError, "trace-1")]
    [InlineData(StatusCodes.Status503ServiceUnavailable, "trace-1")]
    [InlineData(StatusCodes.Status404NotFound, null)]
    public async Task Write_Status_CarriesTheErrorIdOnlyForAFault(int status, string? id)
    {
        var error = await Write(status, HttpMethods.Get);

        Assert.Equal(id, error.GetProperty("id").GetString());
    }

    private static async Task<JsonElement> Write(int status, string method)
    {
        var http = new DefaultHttpContext { TraceIdentifier = "trace-1" };
        http.Request.Method = method;
        http.Response.StatusCode = status;
        http.Response.Body = new MemoryStream();

        await StatusCodeErrorWriter.Write(new StatusCodeContext(http, new StatusCodePagesOptions(), _ => Task.CompletedTask));

        Assert.Equal(status, http.Response.StatusCode);
        Assert.StartsWith("application/json", http.Response.ContentType, StringComparison.Ordinal);
        http.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(http.Response.Body, cancellationToken: TestContext.Current.CancellationToken);

        return Assert.Single(document.RootElement.GetProperty("errors").EnumerateArray()).Clone();
    }
}
