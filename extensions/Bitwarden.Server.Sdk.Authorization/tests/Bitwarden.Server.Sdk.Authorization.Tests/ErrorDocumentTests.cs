using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// Every refusal is written as the standard error document: its status, the code and title for that status, the
/// detail, and the header that caused it when one did.
/// </summary>
public sealed class ErrorDocumentTests
{
    private static async Task<(HttpContext Http, JsonElement Error)> WriteAsync(int status, string detail, string? header = null)
    {
        var http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();

        await ErrorDocument.WriteAsync(http, status, detail, header);

        http.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(http.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        return (http, document.RootElement.GetProperty("errors")[0].Clone());
    }

    [Theory]
    [InlineData(401, "unauthenticated", "The caller is not authenticated.")]
    [InlineData(403, "forbidden", "The caller is not permitted to do this.")]
    [InlineData(400, "invalid-request", "The request cannot be handled.")]
    public async Task WriteAsync_EachStatus_HasItsCodeAndTitle(int status, string code, string title)
    {
        var (http, error) = await WriteAsync(status, "The detail.");

        Assert.Equal(status, http.Response.StatusCode);
        Assert.Equal("application/json; charset=utf-8", http.Response.ContentType);
        Assert.Equal(status.ToString(System.Globalization.CultureInfo.InvariantCulture), error.GetProperty("status").GetString());
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Equal(title, error.GetProperty("title").GetString());
        Assert.Equal("The detail.", error.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task WriteAsync_AHeader_IsTheErrorsSource()
    {
        var (_, error) = await WriteAsync(400, "The detail.", "Bitwarden-Context");

        Assert.Equal("Bitwarden-Context", error.GetProperty("source").GetProperty("header").GetString());
    }

    [Fact]
    public async Task WriteAsync_NoHeader_HasNoSource()
    {
        var (_, error) = await WriteAsync(403, "The detail.");

        Assert.False(error.TryGetProperty("source", out var source) && source.ValueKind != JsonValueKind.Null);
    }
}
