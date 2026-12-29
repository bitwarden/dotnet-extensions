using System.Security.Claims;
using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

public sealed class ContextRequirementsHandlerTests
{
    private static readonly Guid Organization = new("0c000000-0000-4000-8000-00000000000c");

    private static AuthorizationAttribute NoDemands() => new()
    {
        Organization = ContextRequirement.Optional,
        User = ContextRequirement.Optional,
        Provider = ContextRequirement.Optional,
        Settled = true,
    };

    private static ClaimsPrincipal Caller(params string[] scopes) =>
        new(new ClaimsIdentity(scopes.Select(scope => new Claim("scope", scope)), "Bearer"));

    private static async Task<AuthorizationHandlerContext> Handle(
        AuthorizationAttribute options,
        ClaimsPrincipal? caller = null,
        FakeContext? context = null,
        FakeCallerRole? role = null,
        bool productService = false,
        object? resource = null)
    {
        var requirement = new ContextRequirements(options);
        var authorization = new AuthorizationHandlerContext([requirement], caller ?? Caller(), resource);
        await new ContextRequirementsHandler(context ?? new FakeContext(), role ?? new FakeCallerRole(), new TestServiceIdentity(productService))
            .HandleAsync(authorization);
        return authorization;
    }

    private static string Refusal(AuthorizationHandlerContext authorization)
    {
        Assert.True(authorization.HasFailed);
        return Assert.Single(authorization.FailureReasons).Message;
    }

    [Fact]
    public async Task Handle_DemandsMet_Succeeds()
    {
        var authorization = await Handle(NoDemands());

        Assert.True(authorization.HasSucceeded);
    }

    [Fact]
    public async Task Handle_Anonymous_SucceedsWithoutAToken()
    {
        var options = NoDemands();
        options.Anonymous = true;
        options.Scope = "vault.read";
        options.Organization = ContextRequirement.Required;

        var authorization = await Handle(options, new ClaimsPrincipal(new ClaimsIdentity()));

        Assert.True(authorization.HasSucceeded);
    }

    // Left unsucceeded and unfailed, so the caller is challenged with a 401 rather than forbidden.
    [Fact]
    public async Task Handle_Unauthenticated_NeitherSucceedsNorFails()
    {
        var authorization = await Handle(NoDemands(), new ClaimsPrincipal(new ClaimsIdentity([new Claim("scope", "vault.read")])));

        Assert.False(authorization.HasSucceeded);
        Assert.False(authorization.HasFailed);
    }

    [Theory]
    [InlineData("vault.read", true)]
    [InlineData("vault.write", false)]
    [InlineData("Vault.Read", false)]
    public async Task Handle_Scope_MustBeHeldExactly(string held, bool admitted)
    {
        var options = NoDemands();
        options.Scope = "vault.read";

        var authorization = await Handle(options, Caller(held));

        Assert.Equal(admitted, authorization.HasSucceeded);
        if (!admitted)
        {
            Assert.Equal("The 'vault.read' scope is required.", Refusal(authorization));
        }
    }

    [Fact]
    public async Task Handle_EmptyScope_DemandsNone()
    {
        var options = NoDemands();
        options.Scope = string.Empty;

        var authorization = await Handle(options, Caller());

        Assert.True(authorization.HasSucceeded);
    }

    [Theory]
    [InlineData("organization", ContextRequirement.Required, false, $"The '{BitwardenHeaders.Organization}' header is required.")]
    [InlineData("organization", ContextRequirement.Forbidden, true, $"The '{BitwardenHeaders.Organization}' header is not accepted by this operation.")]
    [InlineData("user", ContextRequirement.Required, false, $"The '{BitwardenHeaders.User}' header is required.")]
    [InlineData("user", ContextRequirement.Forbidden, true, $"The '{BitwardenHeaders.User}' header is not accepted by this operation.")]
    [InlineData("provider", ContextRequirement.Required, false, $"The '{BitwardenHeaders.Provider}' header is required.")]
    [InlineData("provider", ContextRequirement.Forbidden, true, $"The '{BitwardenHeaders.Provider}' header is not accepted by this operation.")]
    public async Task Handle_DomainService_ContextRefusalNamesTheHeader(
        string member, ContextRequirement requirement, bool present, string expected)
    {
        var (options, context) = Context(member, requirement, present);

        var authorization = await Handle(options, context: context);

        Assert.Equal(expected, Refusal(authorization));
    }

    [Theory]
    [InlineData("organization", ContextRequirement.Required, false, "The session must name an organization.")]
    [InlineData("organization", ContextRequirement.Forbidden, true, "This operation does not accept a session that names an organization.")]
    [InlineData("user", ContextRequirement.Required, false, "The session must name a person.")]
    [InlineData("user", ContextRequirement.Forbidden, true, "This operation does not accept a session that names a person.")]
    [InlineData("provider", ContextRequirement.Required, false, "The session must name a provider.")]
    [InlineData("provider", ContextRequirement.Forbidden, true, "This operation does not accept a session that names a provider.")]
    public async Task Handle_ProductService_ContextRefusalNamesTheSession(
        string member, ContextRequirement requirement, bool present, string expected)
    {
        var (options, context) = Context(member, requirement, present);

        var authorization = await Handle(options, context: context, productService: true);

        Assert.Equal(expected, Refusal(authorization));
    }

    [Theory]
    [InlineData("organization", ContextRequirement.Required, true)]
    [InlineData("organization", ContextRequirement.Forbidden, false)]
    [InlineData("organization", ContextRequirement.Optional, true)]
    [InlineData("organization", ContextRequirement.Optional, false)]
    [InlineData("user", ContextRequirement.Required, true)]
    [InlineData("user", ContextRequirement.Forbidden, false)]
    [InlineData("provider", ContextRequirement.Required, true)]
    [InlineData("provider", ContextRequirement.Forbidden, false)]
    public async Task Handle_ContextRequirementMet_Succeeds(string member, ContextRequirement requirement, bool present)
    {
        var (options, context) = Context(member, requirement, present);

        var authorization = await Handle(options, context: context);

        Assert.True(authorization.HasSucceeded);
    }

    [Theory]
    [InlineData(OrganizationRole.Owner, true)]
    [InlineData(OrganizationRole.Admin, true)]
    [InlineData(OrganizationRole.User, false)]
    [InlineData(OrganizationRole.None, false)]
    public async Task Handle_OrganizationRole_AtLeastTheOneNamed(OrganizationRole held, bool admitted)
    {
        var options = NoDemands();
        options.OrganizationRole = OrganizationRole.Admin;

        var authorization = await Handle(options, role: new FakeCallerRole(held));

        Assert.Equal(admitted, authorization.HasSucceeded);
        if (!admitted)
        {
            Assert.Equal("The caller must have at least the Admin role in the organization.", Refusal(authorization));
        }
    }

    [Theory]
    [InlineData(ProviderRole.ProviderAdmin, true)]
    [InlineData(ProviderRole.ServiceUser, true)]
    [InlineData(ProviderRole.None, false)]
    public async Task Handle_ProviderRole_AtLeastTheOneNamed(ProviderRole held, bool admitted)
    {
        var options = NoDemands();
        options.ProviderRole = ProviderRole.ServiceUser;

        var authorization = await Handle(options, role: new FakeCallerRole(provider: held));

        Assert.Equal(admitted, authorization.HasSucceeded);
        if (!admitted)
        {
            Assert.Equal("The caller must have at least the ServiceUser role in the provider.", Refusal(authorization));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_Permission_MustBeHeld(bool held)
    {
        var options = NoDemands();
        options.Permission = OrganizationPermission.ManageUsers;

        var authorization = await Handle(options, role: new FakeCallerRole(granted: held ? OrganizationPermission.ManageUsers : null));

        Assert.Equal(held, authorization.HasSucceeded);
        if (!held)
        {
            Assert.Equal("The caller must hold the ManageUsers permission.", Refusal(authorization));
        }
    }

    [Fact]
    public async Task Handle_SeveralUnmet_RefusesForTheFirst()
    {
        var options = NoDemands();
        options.Scope = "vault.read";
        options.Organization = ContextRequirement.Required;
        options.OrganizationRole = OrganizationRole.Owner;

        var authorization = await Handle(options, Caller("vault.write"));

        Assert.Equal("The 'vault.read' scope is required.", Refusal(authorization));
    }

    [Fact]
    public async Task Handle_OrganizationCredential_HoldsTheDeclaredScopeAndNeedsNoPerson()
    {
        var options = NoDemands();
        options.Scope = "vault.read";
        options.User = ContextRequirement.Required;
        var (credential, http) = RequestWithOrganizationCredential("api.organization", "api.organization");

        var authorization = await Handle(
            options, credential, new FakeContext(organization: Organization), productService: true, resource: http);

        Assert.True(authorization.HasSucceeded);
    }

    [Fact]
    public async Task Handle_OrganizationCredential_WithoutTheDeclaredScope_Fails()
    {
        var options = NoDemands();
        options.Scope = "vault.read";
        var (credential, http) = RequestWithOrganizationCredential("api.organization", "vault.read");

        var authorization = await Handle(
            options, credential, new FakeContext(organization: Organization), productService: true, resource: http);

        Assert.Equal("The 'api.organization' scope is required.", Refusal(authorization));
    }

    [Fact]
    public async Task Handle_OrganizationCredential_AtADomainService_IsNotRecognised()
    {
        var options = NoDemands();
        options.Scope = "vault.read";
        var (credential, http) = RequestWithOrganizationCredential("api.organization", "api.organization");

        var authorization = await Handle(
            options, credential, new FakeContext(organization: Organization), productService: false, resource: http);

        Assert.Equal("The 'vault.read' scope is required.", Refusal(authorization));
    }

    [Fact]
    public async Task Handle_OrganizationCredential_WithoutTheRequestAsResource_IsNotRecognised()
    {
        var options = NoDemands();
        options.Scope = "vault.read";
        var (credential, _) = RequestWithOrganizationCredential("api.organization", "api.organization");

        var authorization = await Handle(
            options, credential, new FakeContext(organization: Organization), productService: true, resource: null);

        Assert.Equal("The 'vault.read' scope is required.", Refusal(authorization));
    }

    [Fact]
    public async Task Handle_AnIdentityOfAnotherAuthenticationType_IsUnauthenticated()
    {
        var caller = new ClaimsPrincipal(new ClaimsIdentity([new Claim("scope", "vault.read")], "Cookies"));

        var authorization = await Handle(NoDemands(), caller);

        Assert.False(authorization.HasSucceeded);
        Assert.False(authorization.HasFailed);
    }

    [Fact]
    public async Task Handle_APersonsSessionNamingAnOrganization_StandingUnresolved_Fails()
    {
        var http = PersonsSession();

        var authorization = await Handle(
            NoDemands(), http.User, new FakeContext(organization: Organization), productService: true, resource: http);

        Assert.Equal(
            "The caller's current standing in what their session names wasn't resolved.", Refusal(authorization));
    }

    [Fact]
    public async Task Handle_APersonsSessionNamingAnOrganization_StandingResolved_Succeeds()
    {
        var http = PersonsSession();
        http.Features.Set(CallerStanding.Nothing);

        var authorization = await Handle(
            NoDemands(), http.User, new FakeContext(organization: Organization), productService: true, resource: http);

        Assert.True(authorization.HasSucceeded);
    }

    [Fact]
    public async Task Handle_APersonsSessionNamingAnOrganization_AtADomainService_AsksNoStanding()
    {
        var http = PersonsSession();

        var authorization = await Handle(
            NoDemands(), http.User, new FakeContext(organization: Organization), productService: false, resource: http);

        Assert.True(authorization.HasSucceeded);
    }

    [Fact]
    public async Task Handle_APersonsSessionNamingAnOrganization_NoOperation_AsksNoStanding()
    {
        var http = PersonsSession(endpoint: false);

        var authorization = await Handle(
            NoDemands(), http.User, new FakeContext(organization: Organization), productService: true, resource: http);

        Assert.True(authorization.HasSucceeded);
    }

    private static DefaultHttpContext PersonsSession(bool endpoint = true)
    {
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("sub", Guid.NewGuid().ToString()), new Claim("organization", Organization.ToString())], "Bearer")),
        };

        if (endpoint)
        {
            http.SetEndpoint(new Endpoint(_ => Task.CompletedTask, EndpointMetadataCollection.Empty, "operation"));
        }

        return http;
    }

    private static (AuthorizationAttribute Options, FakeContext Context) Context(
        string member, ContextRequirement requirement, bool present)
    {
        var options = NoDemands();
        var named = present ? Guid.NewGuid() : (Guid?)null;

        switch (member)
        {
            case "organization":
                options.Organization = requirement;
                return (options, new FakeContext(organization: named));
            case "user":
                options.User = requirement;
                return (options, new FakeContext(user: named));
            default:
                options.Provider = requirement;
                return (options, new FakeContext(provider: named));
        }
    }

    private static (ClaimsPrincipal Caller, HttpContext Http) RequestWithOrganizationCredential(string declared, string held)
    {
        var caller = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("client_id", $"organization.{Organization}"),
                new Claim("client_sub", Organization.ToString()),
                new Claim("client_type", "Organization"),
                new Claim("scope", held),
            ],
            "Bearer"));
        var http = new DefaultHttpContext { User = caller };
        http.SetEndpoint(new Endpoint(
            _ => Task.CompletedTask,
            new EndpointMetadataCollection(new AcceptsOrganizationCredentialAttribute(declared)),
            "operation"));
        return (caller, http);
    }

    private sealed class FakeContext(Guid? organization = null, Guid? user = null, Guid? provider = null) : IContext
    {
        public Guid? OrganizationId => organization;

        public Guid? UserId => user;

        public Guid? ProviderId => provider;
    }

    private sealed class FakeCallerRole(
        OrganizationRole organization = OrganizationRole.None,
        ProviderRole provider = ProviderRole.None,
        OrganizationPermission? granted = null) : ICallerRole
    {
        OrganizationRole ICallerRole.Role => organization;

        ProviderRole ICallerRole.ProviderRole => provider;

        public bool Holds(OrganizationPermission permission) =>
            permission == OrganizationPermission.None || permission == granted;
    }
}
