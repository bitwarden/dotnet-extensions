using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Bitwarden.Server.Sdk.Context;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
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
    private const string KeyScope = "api.organization";

    private readonly Standing _standing = new();
    private WebApplication? _app;
    private HttpClient? _client;

    public async ValueTask InitializeAsync() => (_app, _client) = await StartAsync(_standing);

    /// <summary>
    /// Starts a product service composed as PACKAGE.md composes one, or, where a test says, without its current
    /// standing, without the package's fallback policy, or with its own Bearer scheme settings.
    /// </summary>
    private static async Task<(WebApplication App, HttpClient Client)> StartAsync(
        Standing standing,
        bool resolvesStanding = true,
        bool keepsFallbackPolicy = true,
        Action<JwtBearerOptions>? configure = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<IServiceIdentity>(new TestServiceIdentity(isProductService: true));
        builder.Services.AddSingleton<ICurrentStanding>(standing);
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
            configure?.Invoke(options);
        });
        builder.Services.AddAuthorization();
        builder.Services.AddCallerAuthorization();

        if (!keepsFallbackPolicy)
        {
            builder.Services.Configure<AuthorizationOptions>(options => options.FallbackPolicy = null);
        }

        var app = builder.Build();
        app.UseAuthentication();

        if (resolvesStanding)
        {
            app.UseCallerContext();
        }

        app.UseAuthorization();

        Settled(app.MapGet("/admins", () => "admitted"), new AuthorizationAttribute
        {
            Scope = "widgets.read",
            OrganizationRole = OrganizationRole.Admin,
        });
        var either = Settled(app.MapGet("/either", () => "admitted"), new AuthorizationAttribute
        {
            Scope = "widgets.read",
            Organization = ContextRequirement.Optional,
            User = ContextRequirement.Optional,
        });
        either.Add(endpoint => OperationAuthorization.ApplyAnyScope(
            "Either", new AnyScopeAttribute("widgets.read", "widgets.invitations"), endpoint.Metadata));
        Settled(
            app.MapGet("/organization/admins", () => "admitted").WithMetadata(new AcceptsOrganizationCredentialAttribute(KeyScope)),
            new AuthorizationAttribute { Scope = "widgets.read", OrganizationRole = OrganizationRole.Admin });
        Settled(
            app.MapGet("/organization", (IContext context) => context.OrganizationId?.ToString() ?? "none")
                .WithMetadata(new AcceptsOrganizationCredentialAttribute(KeyScope)),
            new AuthorizationAttribute { Scope = "widgets.read", Organization = ContextRequirement.Optional });

        try
        {
            await app.StartAsync(TestContext.Current.CancellationToken);
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }

        return (app, app.GetTestClient());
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

    // A host that leaves out the current standing refuses a person's session naming an organization at every
    // requirement, [AnyScope]'s included, rather than trust the session's claims. The framework combines an [AnyScope]
    // operation's requirement with the fallback policy, which refuses it too, so it is shown here without it as well.
    [Theory]
    [InlineData("/admins", true)]
    [InlineData("/either", true)]
    [InlineData("/admins", false)]
    [InlineData("/either", false)]
    public async Task NoCurrentStanding_403StandingUnresolved(string path, bool keepsFallbackPolicy)
    {
        _standing.Member = MemberStanding.Of(OrganizationRole.Owner);
        var (app, client) = await StartAsync(_standing, resolvesStanding: false, keepsFallbackPolicy);

        await using (app)
        using (client)
        {
            using var response = await Get(client, path, Token("widgets.read"));

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal(ContextRequirementsHandler.StandingUnresolved, await Detail(response));
        }
    }

    // An organization's API key is an owner of the organization its token was issued for (client_sub), so it meets an
    // operation's organization and role requirements when the operation accepts it.
    [Fact]
    public async Task AnOrganizationsKey_AtAnOperationAcceptingIt_AdmittedAsItsOwner()
    {
        using var response = await Get("/organization/admins", OrganizationKey());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // Where the operation requires no organization, only IContext says which one the key is for.
    [Fact]
    public async Task AnOrganizationsKey_AtAnOperationAcceptingIt_TheContextsOrganizationIsTheKeys()
    {
        using var response = await Get("/organization", OrganizationKey());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Organization.ToString(), await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    // A scheme's own challenge that writes a body of its own keeps it: the error document is never written over it.
    [Fact]
    public async Task NoToken_OnChallengeWritesItsOwnBody_ItsBodyKept()
    {
        var (app, client) = await StartAsync(_standing, configure: options => options.Events.OnChallenge = async challenge =>
        {
            challenge.HandleResponse();
            challenge.Response.StatusCode = StatusCodes.Status401Unauthorized;
            challenge.Response.ContentType = "text/plain";
            await challenge.Response.WriteAsync("the scheme's own answer", TestContext.Current.CancellationToken);
        });

        await using (app)
        using (client)
        {
            using var response = await client.GetAsync("/admins", TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("the scheme's own answer", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }
    }

    // A scheme that answers a challenge with another status, as a redirecting scheme does, keeps it.
    [Fact]
    public async Task NoToken_OnChallengeRedirects_302Kept()
    {
        var (app, client) = await StartAsync(_standing, configure: options => options.Events.OnChallenge = challenge =>
        {
            challenge.HandleResponse();
            challenge.Response.Redirect("/sign-in");
            return Task.CompletedTask;
        });

        await using (app)
        using (client)
        {
            using var response = await client.GetAsync("/admins", TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/sign-in", response.Headers.Location?.OriginalString);
            Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }
    }

    // A Success() in OnMessageReceived skips validation and OnTokenValidated, so the person check runs there too: a
    // principal naming no person is refused with the scheme's own 401.
    [Fact]
    public async Task ASuccessOnMessageReceived_NamingNoPerson_401()
    {
        var (app, client) = await StartAsync(_standing, configure: options => options.Events.OnMessageReceived = received =>
        {
            received.Principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("client_id", "organization.0c000000-0000-4000-8000-00000000000c")], "Bearer"));
            received.Success();
            return Task.CompletedTask;
        });

        await using (app)
        using (client)
        {
            using var response = await Get(client, "/admins", "not-a-token");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal(ErrorDetails.Unauthenticated, await Detail(response));
        }
    }

    // A Success() in OnAuthenticationFailed authenticates a token that failed validation without OnTokenValidated, so
    // the person check runs there too: a principal naming no person is refused with the scheme's own 401.
    [Fact]
    public async Task ASuccessOnAuthenticationFailed_NamingNoPerson_401()
    {
        var (app, client) = await StartAsync(_standing, configure: options => options.Events.OnAuthenticationFailed = failed =>
        {
            failed.Principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("client_id", "organization.0c000000-0000-4000-8000-00000000000c")], "Bearer"));
            failed.Success();
            return Task.CompletedTask;
        });

        await using (app)
        using (client)
        {
            using var response = await Get(client, "/admins", "not-a-token");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal(ErrorDetails.Unauthenticated, await Detail(response));
        }
    }

    // Nor would events overriding AuthenticationFailed, which alone calls OnAuthenticationFailed.
    [Fact]
    public async Task EventsOverridingAuthenticationFailed_ServiceStops()
    {
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StartAsync(_standing, configure: options => options.Events = new AcceptsEveryFailedToken()));

        Assert.Equal(PersonSessionTokens.EventsRefused, failure.Message);
    }

    // Nor would events overriding MessageReceived, which alone calls OnMessageReceived.
    [Fact]
    public async Task EventsOverridingMessageReceived_ServiceStops()
    {
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StartAsync(_standing, configure: options => options.Events = new AcceptsEveryMessage()));

        Assert.Equal(PersonSessionTokens.EventsRefused, failure.Message);
    }

    // A Bearer scheme taking its events from EventsType would never run the person check, so the service doesn't start.
    [Fact]
    public async Task EventsType_ServiceStops()
    {
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StartAsync(_standing, configure: options => options.EventsType = typeof(JwtBearerEvents)));

        Assert.Equal(PersonSessionTokens.EventsRefused, failure.Message);
    }

    // Nor would events overriding TokenValidated, which alone calls OnTokenValidated, where the check is.
    [Fact]
    public async Task EventsOverridingTokenValidated_ServiceStops()
    {
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StartAsync(_standing, configure: options => options.Events = new AcceptsEveryToken()));

        Assert.Equal(PersonSessionTokens.EventsRefused, failure.Message);
    }

    private static RouteHandlerBuilder Settled(RouteHandlerBuilder endpoint, AuthorizationAttribute declared)
    {
        endpoint.Add(builder => OperationAuthorization.Apply(
            builder.Metadata, OperationAuthorization.Settle(declared, null, new AuthorizationDefaults(), reads: true)));
        return endpoint;
    }

    private Task<HttpResponseMessage> Get(string path, string token) => Get(_client!, path, token);

    private static async Task<HttpResponseMessage> Get(HttpClient client, string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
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

    /// <summary>
    /// An organization's API key, as the server's Identity issues it: the client's own claims prefixed <c>client_</c>,
    /// its organization in <c>client_sub</c>, and no <c>sub</c>.
    /// </summary>
    private static string OrganizationKey() =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = ContextTokens.Issuer,
            Audience = ((IServiceIdentity)new TestServiceIdentity(isProductService: true)).Audience,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Claims = new Dictionary<string, object>
            {
                ["client_id"] = $"organization.{Organization}",
                ["client_sub"] = Organization.ToString(),
                ["client_type"] = "Organization",
                ["scope"] = KeyScope,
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
    /// Events accepting every token that fails validation.
    /// </summary>
    private sealed class AcceptsEveryFailedToken : JwtBearerEvents
    {
        public override Task AuthenticationFailed(AuthenticationFailedContext context)
        {
            context.Success();
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Events accepting every request before its token is read.
    /// </summary>
    private sealed class AcceptsEveryMessage : JwtBearerEvents
    {
        public override Task MessageReceived(MessageReceivedContext context)
        {
            context.Success();
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Events that accept every validated token themselves, never calling <see cref="JwtBearerEvents.OnTokenValidated"/>.
    /// </summary>
    private sealed class AcceptsEveryToken : JwtBearerEvents
    {
        public override Task TokenValidated(TokenValidatedContext context)
        {
            context.Success();
            return Task.CompletedTask;
        }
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
