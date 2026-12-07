using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Service.Tests.TestHost;

namespace Bitwarden.Server.Sdk.Service.Tests.Authorization;

/// <summary>
/// How an operation's declared authorization is settled at startup.
/// </summary>
public sealed class OperationAuthorizationTests
{
    // It checks scopes only, so an operation also demanding anything else is refused at startup.
    [Theory]
    [InlineData("organization")]
    [InlineData("user")]
    [InlineData("provider")]
    [InlineData("organization-role")]
    [InlineData("permission")]
    [InlineData("provider-role")]
    [InlineData("anonymous")]
    public void ApplyAnyScope_CombinedWithAnotherRequirement_Refused(string requirement)
    {
        var settled = new AuthorizationAttribute
        {
            Organization = ContextRequirement.Optional,
            User = ContextRequirement.Optional,
            Provider = ContextRequirement.Forbidden,
            Settled = true,
        };
        switch (requirement)
        {
            case "organization": settled.Organization = ContextRequirement.Required; break;
            case "user": settled.User = ContextRequirement.Forbidden; break;
            case "provider": settled.Provider = ContextRequirement.Required; break;
            case "organization-role": settled.OrganizationRole = OrganizationRole.Admin; break;
            case "permission": settled.Permission = OrganizationPermission.ManageUsers; break;
            case "provider-role": settled.ProviderRole = ProviderRole.ServiceUser; break;
            default: settled.Anonymous = true; break;
        }

        var refusal = Assert.Throws<InvalidOperationException>(() => OperationAuthorization.ApplyAnyScope(
            "probe", new AnyScopeAttribute(SessionHost.Scope, SessionHost.OtherScope), new List<object> { settled }));

        Assert.Equal(
            "'probe' is marked [AnyScope], which checks scopes only. Declare its organization and user optional, "
            + "its provider optional or forbidden, and check the rest in the operation.",
            refusal.Message);
    }

    [Theory]
    [InlineData(ContextRequirement.Optional, false)]
    [InlineData(ContextRequirement.Forbidden, true)]
    public void ApplyAnyScope_ScopesOnly_ReplacesTheRequirement(ContextRequirement provider, bool forbidsProvider)
    {
        var settled = new AuthorizationAttribute
        {
            Organization = ContextRequirement.Optional,
            User = ContextRequirement.Optional,
            Provider = provider,
            Settled = true,
        };
        var metadata = new List<object> { settled };

        OperationAuthorization.ApplyAnyScope("probe", new AnyScopeAttribute(SessionHost.Scope, SessionHost.OtherScope), metadata);

        var replaced = Assert.IsType<AnyScopeRequirement>(Assert.Single(metadata));
        Assert.Equal(new[] { SessionHost.Scope, SessionHost.OtherScope }, replaced.Scopes);
        Assert.Equal(forbidsProvider, replaced.ForbidsProvider);
    }

    [Fact]
    public void ApplyAnyScope_NamingNoScope_Refused()
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => OperationAuthorization.ApplyAnyScope(
            "probe", new AnyScopeAttribute(), new List<object> { Optional() }));

        Assert.Equal("'probe' is marked [AnyScope] but names no scope.", refusal.Message);
    }

    // Nothing settled to replace (or more than one): refused rather than leaving an operation open.
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void ApplyAnyScope_NotExactlyOneSettled_Refused(int settled)
    {
        var metadata = new List<object> { new AuthorizationAttribute { Scope = SessionHost.Scope } };
        for (var i = 0; i < settled; i++)
        {
            metadata.Add(Optional());
        }

        var refusal = Assert.Throws<InvalidOperationException>(() => OperationAuthorization.ApplyAnyScope(
            "probe", new AnyScopeAttribute(SessionHost.Scope), metadata));

        Assert.Equal("'probe' is marked [AnyScope] but has no settled authorization to replace.", refusal.Message);
    }

    [Fact]
    public void Settle_MostSpecificWinsMemberByMember()
    {
        var settled = OperationAuthorization.Settle(
            new AuthorizationAttribute { User = ContextRequirement.Required },
            new AuthorizationAttribute { User = ContextRequirement.Forbidden, Organization = ContextRequirement.Optional },
            new AuthorizationDefaults { ReadScope = "read", WriteScope = "write" },
            reads: true);

        Assert.True(settled.Settled);
        Assert.Equal(ContextRequirement.Required, settled.User);
        Assert.Equal(ContextRequirement.Optional, settled.Organization);
        Assert.Equal(ContextRequirement.Forbidden, settled.Provider);
    }

    [Theory]
    [InlineData("operation", "class", true, "operation")]
    [InlineData(null, "class", true, "class")]
    [InlineData("", "class", true, "class")]
    [InlineData(null, null, true, "read")]
    [InlineData(null, null, false, "write")]
    [InlineData(null, "", false, "write")]
    public void Settle_Scope_OperationThenClassThenTheServicesForItsKind(string? declared, string? inherited, bool reads, string expected)
    {
        var settled = OperationAuthorization.Settle(
            new AuthorizationAttribute { Scope = declared },
            new AuthorizationAttribute { Scope = inherited },
            new AuthorizationDefaults { ReadScope = "read", WriteScope = "write" },
            reads);

        Assert.Equal(expected, settled.Scope);
    }

    [Fact]
    public void Settle_NoScopeAnywhere_RefusesToStart()
    {
        var refusal = Assert.Throws<InvalidOperationException>(() =>
            OperationAuthorization.Settle(null, null, new AuthorizationDefaults(), reads: true));

        Assert.Equal(
            "An operation that isn't open to anybody demands no scope. Declare its scope with [Authorization(Scope = ...)] "
            + "on it or its class, or set the service's ReadScope and WriteScope.",
            refusal.Message);
    }

    // An inherited Anonymous is dropped, which leaves the operations closed.
    [Fact]
    public void Settle_AnonymousOnTheClass_IsDropped()
    {
        var settled = OperationAuthorization.Settle(null, new AuthorizationAttribute { Anonymous = true }, new AuthorizationDefaults { ReadScope = "read", WriteScope = "write" }, reads: true);

        Assert.False(settled.Anonymous);
    }

    // Dropped, an inherited role or permission would leave the operations open to any member, so it is refused.
    [Theory]
    [InlineData("organization role")]
    [InlineData("permission")]
    [InlineData("provider role")]
    public void Settle_ARoleOrPermissionOnTheClass_Refused(string declared)
    {
        var inherited = declared switch
        {
            "organization role" => new AuthorizationAttribute { OrganizationRole = OrganizationRole.Owner },
            "permission" => new AuthorizationAttribute { Permission = OrganizationPermission.ManageUsers },
            _ => new AuthorizationAttribute { ProviderRole = ProviderRole.ProviderAdmin },
        };

        var refusal = Assert.Throws<InvalidOperationException>(() => OperationAuthorization.Settle(null, inherited, new AuthorizationDefaults { ReadScope = "read", WriteScope = "write" }, reads: true));

        Assert.Equal(
            "A role or a permission is declared on a class, where no operation would demand it. Declare it on each "
                + "operation.",
            refusal.Message);
    }

    // An anonymous operation also says so to the framework, which otherwise challenges before any requirement runs.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Apply_Anonymous_AllowsAnonymousToo(bool anonymous)
    {
        var metadata = new List<object>();
        var settled = new AuthorizationAttribute { Anonymous = anonymous, Settled = true };

        OperationAuthorization.Apply(metadata, settled);

        Assert.Same(settled, metadata[0]);
        Assert.Equal(anonymous, metadata.OfType<Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute>().Any());
    }

    [Theory]
    [InlineData(true, false, "organizationId", typeof(Guid))]
    [InlineData(true, false, "body", typeof(NamedOrganization))]
    [InlineData(false, true, "providerId", typeof(Guid))]
    [InlineData(false, true, "body", typeof(NamedProvider))]
    public void CheckNamesOwner_NamedInThePathOrTheBody_Accepted(bool organization, bool provider, string parameter, Type type)
    {
        CheckNamesOwner(
            "probe", organization, provider, [(parameter, type)], new List<object> { NamesOwner() });
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void CheckNamesOwner_NamedNowhere_Refused(bool organization, bool provider)
    {
        var expected = organization
            ? "'probe' names an organization in its request, so its path must carry {organizationId} or its body implement INamesOrganization."
            : "'probe' names a provider in its request, so its path must carry {providerId} or its body implement INamesProvider.";

        var refusal = Assert.Throws<InvalidOperationException>(() => CheckNamesOwner(
            "probe", organization, provider, [("id", typeof(Guid))], new List<object> { NamesOwner() }));

        Assert.Equal(expected, refusal.Message);
    }

    [Theory]
    [InlineData("none-settled")]
    [InlineData("anonymous")]
    [InlineData("user-optional")]
    [InlineData("organization-optional")]
    [InlineData("provider-optional")]
    public void CheckNamesOwner_NotRequiringAPersonAndForbiddingTheSessionsOwn_Refused(string kind)
    {
        var settled = NamesOwner();
        switch (kind)
        {
            case "anonymous": settled.Anonymous = true; break;
            case "user-optional": settled.User = ContextRequirement.Optional; break;
            case "organization-optional": settled.Organization = ContextRequirement.Optional; break;
            case "provider-optional": settled.Provider = ContextRequirement.Optional; break;
        }

        var metadata = kind == "none-settled" ? new List<object>() : new List<object> { settled };

        var refusal = Assert.Throws<InvalidOperationException>(() => CheckNamesOwner(
            "probe",
            organization: kind != "provider-optional",
            provider: kind == "provider-optional",
            [("organizationId", typeof(Guid)), ("providerId", typeof(Guid))],
            metadata));

        Assert.Equal(
            "'probe' names an organization or provider in its request, so it must require a person "
            + "and forbid the session from naming one too: the one it names is the one it means.",
            refusal.Message);
    }

    [Theory]
    [InlineData("organization-role")]
    [InlineData("permission")]
    [InlineData("provider-role")]
    public void CheckNamesOwner_DemandingARoleOrPermission_Refused(string kind)
    {
        var settled = NamesOwner();
        switch (kind)
        {
            case "organization-role": settled.OrganizationRole = OrganizationRole.User; break;
            case "permission": settled.Permission = OrganizationPermission.ManageUsers; break;
            default: settled.ProviderRole = ProviderRole.ServiceUser; break;
        }

        var refusal = Assert.Throws<InvalidOperationException>(() => CheckNamesOwner(
            "probe", organization: true, provider: false, [("organizationId", typeof(Guid))], new List<object> { settled }));

        Assert.Equal(
            "'probe' names an organization or provider its session was not issued for, so it may "
            + "demand no role or permission: the caller holds none there.",
            refusal.Message);
    }

    public static TheoryData<Attribute> Incompatible() => new()
    {
        new AcceptsOrganizationCredentialAttribute("api.organization"),
        new AcceptsSendCredentialAttribute(),
        new CreatesOrganizationAttribute(),
    };

    [Theory]
    [MemberData(nameof(Incompatible))]
    public void CheckNamesOwner_AlsoAcceptingACredentialOrCreating_Refused(Attribute declaration)
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => CheckNamesOwner(
            "probe", organization: true, provider: false, [("organizationId", typeof(Guid))], new List<object> { NamesOwner(), declaration }));

        Assert.Equal(
            "'probe' names an organization or provider in its request; it can't also accept an "
            + "organization's or a Send's credential, or create an organization.",
            refusal.Message);
    }

    [Fact]
    public void CheckAcceptsSendCredential_ScopedAndForbiddingUserAndOrganization_Accepted()
    {
        OperationAuthorization.CheckAcceptsSendCredential("probe", new List<object> { SendOnly() });
    }

    [Theory]
    [InlineData("none-settled")]
    [InlineData("no-scope")]
    [InlineData("user-optional")]
    [InlineData("organization-optional")]
    [InlineData("anonymous")]
    public void CheckAcceptsSendCredential_NotScopedToTheSendAlone_Refused(string kind)
    {
        var settled = SendOnly();
        switch (kind)
        {
            case "no-scope": settled.Scope = string.Empty; break;
            case "user-optional": settled.User = ContextRequirement.Optional; break;
            case "organization-optional": settled.Organization = ContextRequirement.Optional; break;
            case "anonymous": settled.Anonymous = true; break;
        }

        var metadata = kind == "none-settled" ? new List<object>() : new List<object> { settled };

        var refusal = Assert.Throws<InvalidOperationException>(() => OperationAuthorization.CheckAcceptsSendCredential("probe", metadata));

        Assert.Equal(
            "'probe' accepts a Send credential, so it must demand a scope and forbid both a user "
            + "and an organization: the credential names a Send and nobody.",
            refusal.Message);
    }

    public static TheoryData<Attribute> AlsoAnOwner() => new()
    {
        new AcceptsOrganizationCredentialAttribute("api.organization"),
        new NamesOrganizationAttribute(),
        new NamesProviderAttribute(),
    };

    [Theory]
    [MemberData(nameof(AlsoAnOwner))]
    public void CheckAcceptsSendCredential_AlsoAnOrganizationsCredentialOrANamedOwner_RefusedNamingAllThree(Attribute declaration)
    {
        var refusal = Assert.Throws<InvalidOperationException>(() =>
            OperationAuthorization.CheckAcceptsSendCredential("probe", new List<object> { SendOnly(), declaration }));

        Assert.Equal(
            "'probe' accepts a Send credential; it can't also accept an organization's credential or name an "
            + "organization or provider in its request.",
            refusal.Message);
    }

    [Fact]
    public void CheckCreatesOrganization_ForbiddingOneAndRequiringAPerson_Accepted()
    {
        OperationAuthorization.CheckCreatesOrganization("probe", new List<object> { NamesOwner() });
    }

    [Theory]
    [InlineData("none-settled")]
    [InlineData("organization-optional")]
    [InlineData("user-optional")]
    [InlineData("anonymous")]
    public void CheckCreatesOrganization_OtherwiseDeclared_Refused(string kind)
    {
        var settled = NamesOwner();
        switch (kind)
        {
            case "organization-optional": settled.Organization = ContextRequirement.Optional; break;
            case "user-optional": settled.User = ContextRequirement.Optional; break;
            case "anonymous": settled.Anonymous = true; break;
        }

        var metadata = kind == "none-settled" ? new List<object>() : new List<object> { settled };

        var refusal = Assert.Throws<InvalidOperationException>(() => OperationAuthorization.CheckCreatesOrganization("probe", metadata));

        Assert.Equal(
            "'probe' creates an organization, so it must forbid naming one and require a person: "
            + "the organization it may name is the one it creates.",
            refusal.Message);
    }

    private static AuthorizationAttribute Optional() => new()
    {
        Organization = ContextRequirement.Optional,
        User = ContextRequirement.Optional,
        Provider = ContextRequirement.Forbidden,
        Settled = true,
    };

    /// <summary>
    /// What an operation naming an organization or provider, or creating one, must settle: a person, and neither
    /// named by the session.
    /// </summary>
    private static AuthorizationAttribute NamesOwner() => new()
    {
        Organization = ContextRequirement.Forbidden,
        User = ContextRequirement.Required,
        Provider = ContextRequirement.Forbidden,
        Settled = true,
    };

    private static AuthorizationAttribute SendOnly() => new()
    {
        Scope = SessionHost.SendScope,
        Organization = ContextRequirement.Forbidden,
        User = ContextRequirement.Forbidden,
        Provider = ContextRequirement.Forbidden,
        Settled = true,
    };

    /// <summary>
    /// Checks an operation whose handler takes these parameters, each one's name also a value its route carries.
    /// </summary>
    private static void CheckNamesOwner(
        string name, bool organization, bool provider, (string Name, Type Type)[] parameters, IList<object> metadata) =>
        OperationAuthorization.CheckNamesOwner(
            name,
            organization,
            provider,
            parameters.Select(parameter => parameter.Name),
            parameters.Select(parameter => parameter.Type),
            metadata);
}
