using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Bitwarden.Server.Sdk.Context;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// The package composed into a product service's pipeline as PACKAGE.md composes a host, called over HTTP: what the
/// framework does with the pieces together, which no test of one piece shows.
/// </summary>
public sealed class ComposedHostTests : IAsyncLifetime
{
    private static readonly Guid Organization = new("0c000000-0000-4000-8000-00000000000c");
    private static readonly Guid Person = new("a1000000-0000-4000-8000-00000000000a");

    private readonly Standing _standing = new();
    private WebApplication? _app;
    private HttpClient? _client;

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<IServiceIdentity>(new TestServiceIdentity(isProductService: true));
        builder.Services.AddSingleton<ICurrentStanding>(_standing);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = ContextTokens.Issuer,
                IssuerSigningKey = ContextTokens.Key,
            };
            options.Events = new JwtBearerEvents
            {
                OnForbidden = forbidden =>
                {
                    forbidden.Response.Headers["X-Forbidden-Ran"] = "true";
                    return Task.CompletedTask;
                },
            };
        });
        builder.Services.AddAuthorization();
        builder.Services.AddCallerAuthorization();

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseCurrentStanding();
        _app.UseAuthorization();

        Settled(_app.MapGet("/admins", () => "admitted"), new AuthorizationAttribute
        {
            Scope = "widgets.read",
            OrganizationRole = OrganizationRole.Admin,
        });
        var either = Settled(_app.MapGet("/either", () => "admitted"), new AuthorizationAttribute
        {
            Scope = "widgets.read",
            Organization = ContextRequirement.Optional,
            User = ContextRequirement.Optional,
        });
        either.Add(endpoint => OperationAuthorization.ApplyAnyScope(
            "Either", new AnyScopeAttribute("widgets.read", "widgets.invitations"), endpoint.Metadata));

        await _app.StartAsync(TestContext.Current.CancellationToken);
        _client = _app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();

        if (_app is not null)
        {
            await _app.DisposeAsync();
        }
    }

    [Fact]
    public async Task NoToken_401WithTheSchemesChallengeAndTheErrorDocument()
    {
        using var response = await _client!.GetAsync("/admins", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
        Assert.Equal(ErrorDetails.Unauthenticated, await Detail(response));
    }

    [Fact]
    public async Task AnAdministratorNow_Admitted()
    {
        _standing.Member = MemberStanding.Of(OrganizationRole.Admin);

        using var response = await Get("/admins", Token("widgets.read"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AnOrdinaryMemberNow_403FromTheSchemesForbidWithTheReason()
    {
        _standing.Member = MemberStanding.Of(OrganizationRole.User);

        using var response = await Get("/admins", Token("widgets.read"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("true", Assert.Single(response.Headers.GetValues("X-Forbidden-Ran")));
        Assert.Equal("The caller must have at least the Admin role in the organization.", await Detail(response));
    }

    [Fact]
    public async Task NoLongerAMember_404AndTheOperationNeverReached()
    {
        _standing.Member = null;

        using var response = await Get("/admins", Token("widgets.read"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal((ErrorCodes.NotFound, ErrorDetails.NotFound), await CodeAndDetail(response));
    }

    [Theory]
    [InlineData("widgets.read")]
    [InlineData("widgets.invitations")]
    public async Task AnyScope_EitherScope_Admitted(string scope)
    {
        _standing.Member = MemberStanding.Of(OrganizationRole.User);

        using var response = await Get("/either", Token(scope));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AnyScope_NeitherScope_Forbidden()
    {
        _standing.Member = MemberStanding.Of(OrganizationRole.User);

        using var response = await Get("/either", Token("vault.read"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("One of the 'widgets.read', 'widgets.invitations' scopes is required.", await Detail(response));
    }

    private static RouteHandlerBuilder Settled(RouteHandlerBuilder endpoint, AuthorizationAttribute declared)
    {
        endpoint.Add(builder => OperationAuthorization.Apply(
            builder.Metadata, OperationAuthorization.Settle(declared, null, new AuthorizationDefaults(), reads: true)));
        return endpoint;
    }

    private async Task<HttpResponseMessage> Get(string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client!.SendAsync(request, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A person's session for the organization, addressed to this service, granting one scope.
    /// </summary>
    private static string Token(string scope) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = ContextTokens.Issuer,
            Audience = ((IServiceIdentity)new TestServiceIdentity(isProductService: true)).Audience,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = Person.ToString(),
                ["organization"] = Organization.ToString(),
                ["scope"] = scope,
            },
            SigningCredentials = new SigningCredentials(ContextTokens.Key, SecurityAlgorithms.HmacSha256),
        });

    private static async Task<(string? Code, string? Detail)> CodeAndDetail(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var error = Assert.Single(document.RootElement.GetProperty("errors").EnumerateArray());
        return (error.GetProperty("code").GetString(), error.GetProperty("detail").GetString());
    }

    private static async Task<string?> Detail(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return Assert.Single(document.RootElement.GetProperty("errors").EnumerateArray()).GetProperty("detail").GetString();
    }

    /// <summary>
    /// What the person holds now in the organization, as a test sets it.
    /// </summary>
    private sealed class Standing : ICurrentStanding
    {
        public MemberStanding? Member { get; set; }

        public Task<MemberStanding?> MembershipAsync(Guid person, Guid organization, CancellationToken cancellationToken = default) =>
            Task.FromResult(person == Person && organization == Organization ? Member : null);

        public Task<Guid?> ProviderOfAsync(Guid organization, CancellationToken cancellationToken = default) =>
            Task.FromResult<Guid?>(null);

        public Task<ProviderRole?> ProviderRoleAsync(Guid person, Guid provider, CancellationToken cancellationToken = default) =>
            Task.FromResult<ProviderRole?>(null);
    }
}
