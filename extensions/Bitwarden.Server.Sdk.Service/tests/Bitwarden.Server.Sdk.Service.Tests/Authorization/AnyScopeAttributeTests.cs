using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Bitwarden.Server.Sdk.Context;
using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Service.Tests.TestHost;

namespace Bitwarden.Server.Sdk.Service.Tests.Authorization;

/// <summary>
/// [AnyScope]: an operation any one of several scopes admits, which then decides what each may ask.
/// </summary>
public sealed class AnyScopeAttributeTests
{
    private static async Task<(HttpStatusCode Status, string? Note, string? Detail)> Get(SessionHost service, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/probes/any-scope");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await service.Client().SendAsync(request, TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        if (response.StatusCode != HttpStatusCode.OK)
        {
            return (response.StatusCode, null, Detail(document));
        }

        return (response.StatusCode, document.RootElement.GetProperty("data").GetProperty("attributes").GetProperty("note").GetString(), null);
    }

    [Theory]
    [InlineData(SessionHost.Scope, "True False")]
    [InlineData(SessionHost.OtherScope, "False True")]
    public async Task Get_EitherScope_Admitted(string scope, string expected)
    {
        await using var service = await SessionHost.StartAsync(productService: false);

        var (status, note, _) = await Get(service, SessionHost.Token(null, scope));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(expected, note);
    }

    [Fact]
    public async Task Get_NeitherScope_Forbidden()
    {
        await using var service = await SessionHost.StartAsync(productService: false);

        var (status, _, detail) = await Get(service, SessionHost.Token(null, SessionHost.WriteScope));

        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("One of the 'probes.read', 'probes.other' scopes is required.", detail);
    }

    [Fact]
    public async Task Get_NoToken_Unauthorized()
    {
        await using var service = await SessionHost.StartAsync(productService: false);

        var (status, _, detail) = await Get(service, null);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal(ErrorDetails.Unauthenticated, detail);
    }

    // Its provider left forbidden, as by default: a call naming one is refused, whichever scope it holds.
    [Fact]
    public async Task Get_NamingAProviderWhereItIsForbidden_Forbidden()
    {
        await using var service = await SessionHost.StartAsync(productService: false);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/probes/any-scope");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SessionHost.Token(null, SessionHost.Scope));
        request.Headers.Add(BitwardenHeaders.Provider, Guid.NewGuid().ToString());

        using var response = await service.Client().SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal($"The '{BitwardenHeaders.Provider}' header is not accepted by this operation.", Detail(document));
    }

    private static string? Detail(JsonDocument document) =>
        document.RootElement.GetProperty("errors")[0].GetProperty("detail").GetString();
}
