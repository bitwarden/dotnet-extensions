using System.Net;
using System.Security.Claims;
using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// The current request's context: in a product service the validated session's and the connection's, never a header;
/// in a domain service what the verified context token says, and only from another service; outside a request, the
/// scope a consumer began.
/// </summary>
public sealed class CurrentContextTests
{
    private static readonly Guid Organization = new("0c000000-0000-4000-8000-00000000000c");
    private static readonly Guid OtherOrganization = new("0d000000-0000-4000-8000-00000000000d");
    private static readonly Guid Person = new("a1000000-0000-4000-8000-00000000000a");
    private static readonly Guid Provider = new("b2000000-0000-4000-8000-00000000000b");

    private static DefaultHttpContext Request(Claim[]? claims = null, bool authenticated = true) => new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity(claims ?? [], authenticated ? "Bearer" : null)),
    };

    private static CurrentContext Product(HttpContext? http) =>
        new(new HttpContextAccessor { HttpContext = http }, isProductService: true);

    private static CurrentContext Domain(HttpContext? http) =>
        new(new HttpContextAccessor { HttpContext = http });

    private static Claim C(string type, string value) => new(type, value);

    /// <summary>
    /// An organization's API key, as the server's Identity issues it: the client's own claims prefixed <c>client_</c>,
    /// its organization in <c>client_sub</c>, and no <c>sub</c>.
    /// </summary>
    private static Claim[] OrganizationKey() =>
        [C("client_id", $"organization.{Organization}"), C("client_sub", Organization.ToString()), C("client_type", "Organization")];

    /// <summary>
    /// A call from another service whose context token said all of this, kept as the middleware keeps it.
    /// </summary>
    private static DefaultHttpContext Called(string client = "internal.gadget-service", bool authenticated = true)
    {
        var http = Request([C(InternalCaller.ClientClaim, client)], authenticated);
        ContextHeaders.Keep(http, new VerifiedContext(
            Organization,
            Person,
            Provider,
            new ContextValue
            {
                ClientIp = "192.0.2.10",
                DeviceType = "9",
                DeviceIdentifier = "device-one",
                Credential = CallerCredential.System,
                RecordedUser = Person,
                RecordedProvider = Provider,
                Organizations = [Organization, OtherOrganization],
                FlagKind = FlagSubjectKind.ServiceAccount,
                FlagKey = Person,
                ClientVersion = "2026.10.1",
                ClientVersionIsPrerelease = true,
            },
            "a-context-token",
            ContextToken.Asserted));
        return http;
    }

    private static void AssertEmpty(IContext context)
    {
        Assert.Null(context.OrganizationId);
        Assert.Null(context.UserId);
        Assert.Null(context.ProviderId);
        Assert.Null(context.ClientIpAddress);
        Assert.Null(context.DeviceType);
        Assert.Null(context.DeviceIdentifier);
        Assert.Null(context.Credential);
        Assert.Null(context.RecordedUserId);
        Assert.Null(context.RecordedProviderId);
        Assert.Null(context.UserOrganizationIds);
        Assert.Equal(FlagSubjectKind.User, context.FlagSubjectKind);
        Assert.Null(context.FlagSubjectKey);
        Assert.Null(context.ClientVersion);
        Assert.False(context.ClientVersionIsPrerelease);
    }

    [Fact]
    public void FlagSubject_DomainService_WhatTheCallingServiceCarried()
    {
        var context = Domain(Called());

        Assert.Equal(FlagSubjectKind.ServiceAccount, context.FlagSubjectKind);
        Assert.Equal(Person, context.FlagSubjectKey);
        Assert.Equal("2026.10.1", context.ClientVersion);
        Assert.True(context.ClientVersionIsPrerelease);
    }

    // The server's IdentityClientType, from the token's type claim.
    [Theory]
    [InlineData(null, FlagSubjectKind.User)]
    [InlineData("User", FlagSubjectKind.User)]
    [InlineData("ServiceAccount", FlagSubjectKind.ServiceAccount)]
    [InlineData("AccessConnector", FlagSubjectKind.AccessConnector)]
    [InlineData("Send", FlagSubjectKind.User)]
    [InlineData("organization", FlagSubjectKind.User)]
    [InlineData("1", FlagSubjectKind.User)]
    public void FlagSubject_ProductService_TheTokensType(string? type, FlagSubjectKind kind)
    {
        Claim[] claims = type is null ? [C("sub", Person.ToString())] : [C("sub", Person.ToString()), C("type", type)];

        Assert.Equal(kind, Product(Request(claims)).FlagSubjectKind);
    }

    // Identity writes an organization's API key's type as client_type, so the server's feature flag context takes it
    // for a User's: nobody in particular, in the key's organization.
    [Fact]
    public void FlagSubject_ProductService_AnOrganizationsKey_NobodyInItsOrganization()
    {
        var context = Product(Request(OrganizationKey()));

        Assert.Equal(FlagSubjectKind.User, context.FlagSubjectKind);
        Assert.Null(context.FlagSubjectKey);
        Assert.Equal([Organization], context.UserOrganizationIds);
    }

    // A token typed Organization is the server's IdentityClientType.Organization, keyed by the organization whose key
    // the token is.
    [Fact]
    public void FlagSubject_ProductService_AnOrganizationsKeyTypedOrganization_TheOrganization()
    {
        var context = Product(Request([.. OrganizationKey(), C("type", "Organization")]));

        Assert.Equal(FlagSubjectKind.Organization, context.FlagSubjectKind);
        Assert.Equal(Organization, context.FlagSubjectKey);
    }

    [Fact]
    public void FlagSubject_ProductService_APersonByTheirSubject()
    {
        var context = Product(Request([C("sub", Person.ToString()), C("organizations", Organization.ToString())]));

        Assert.Equal(Person, context.FlagSubjectKey);
        Assert.Equal([Organization], context.UserOrganizationIds);
    }

    [Fact]
    public void FlagSubject_ProductService_ASendIsNobody()
    {
        var context = Product(Request([C("type", "Send"), C("sub", Person.ToString()), C("organizations", Organization.ToString())]));

        Assert.Null(context.FlagSubjectKey);
        Assert.Null(context.UserOrganizationIds);
    }

    [Fact]
    public void FlagSubject_ProductService_AMachineAccountByItsAccount_ElseItsOrganization()
    {
        var machine = Guid.NewGuid();

        var byAccount = Product(Request([C("type", "ServiceAccount"), C("service_account", machine.ToString()), C("organization", Organization.ToString())])).FlagSubjectKey;
        var byOrganization = Product(Request([C("type", "ServiceAccount"), C("organization", Organization.ToString())])).FlagSubjectKey;

        Assert.Equal(machine, byAccount);
        Assert.Equal(Organization, byOrganization);
    }

    [Fact]
    public void FlagSubject_ProductService_Unauthenticated_Nobody()
    {
        var context = Product(Request([C("type", "Organization"), C("organization", Organization.ToString())], authenticated: false));

        Assert.Equal(FlagSubjectKind.User, context.FlagSubjectKind);
        Assert.Null(context.FlagSubjectKey);
    }

    [Theory]
    [InlineData("2026.10.1", "1", "2026.10.1", true)]
    [InlineData("2026.010.01", null, "2026.10.1", false)]
    [InlineData("2026.10.1", "0", "2026.10.1", false)]
    [InlineData("not-a-version", "1", null, false)]
    [InlineData(null, "1", null, false)]
    public void ClientVersion_ProductService_TheHeaderAsAVersion(string? header, string? prerelease, string? version, bool isPrerelease)
    {
        var http = Request();
        if (header is not null)
        {
            http.Request.Headers["Bitwarden-Client-Version"] = header;
        }

        if (prerelease is not null)
        {
            http.Request.Headers["Is-Prerelease"] = prerelease;
        }

        var context = Product(http);

        Assert.Equal(version, context.ClientVersion);
        Assert.Equal(isPrerelease, context.ClientVersionIsPrerelease);
    }

    // The server's Enum.TryParse takes a device type's name too; the number is what is carried.
    [Theory]
    [InlineData("Android", "0")]
    [InlineData("WindowsCLI", "23")]
    [InlineData("9", "9")]
    [InlineData("android", null)]
    [InlineData("Chrome", null)]
    public void DeviceType_ProductService_ANumberOrAName(string header, string? carried)
    {
        var http = Request();
        http.Request.Headers["Device-Type"] = header;

        Assert.Equal(carried, Product(http).DeviceType);
    }

    [Fact]
    public void Everything_DomainService_FromAnotherService_IsWhatItsTokenSaid()
    {
        var context = Domain(Called());

        Assert.Equal(Organization, context.OrganizationId);
        Assert.Equal(Person, context.UserId);
        Assert.Equal(Provider, context.ProviderId);
        Assert.Equal("192.0.2.10", context.ClientIpAddress);
        Assert.Equal("9", context.DeviceType);
        Assert.Equal("device-one", context.DeviceIdentifier);
        Assert.Equal(CallerCredential.System, context.Credential);
        Assert.Equal(Person, context.RecordedUserId);
        Assert.Equal(Provider, context.RecordedProviderId);
        Assert.Equal([Organization, OtherOrganization], context.UserOrganizationIds);
    }

    [Theory]
    [InlineData("web")]
    [InlineData("internal.")]
    [InlineData("Internal.gadget-service")]
    [InlineData("organization.0c000000-0000-4000-8000-00000000000c")]
    public void Everything_DomainService_FromAnybodyButAService_IsEmpty(string client)
    {
        AssertEmpty(Domain(Called(client)));
    }

    [Fact]
    public void Everything_DomainService_Unauthenticated_IsEmpty()
    {
        AssertEmpty(Domain(Called(authenticated: false)));
    }

    // The plain headers are only ever a copy of the token: with nothing verified, a domain service reads nothing.
    [Fact]
    public void Everything_DomainService_PlainHeadersAlone_AreIgnored()
    {
        var http = Request([C(InternalCaller.ClientClaim, "internal.gadget-service")]);
        http.Request.Headers[BitwardenHeaders.Organization] = Organization.ToString();
        http.Request.Headers[BitwardenHeaders.User] = Person.ToString();
        http.Request.Headers[BitwardenHeaders.Context] = """{"v":1,"deviceType":"9"}""";
        http.Request.Headers["Device-Type"] = "9";

        AssertEmpty(Domain(http));
    }

    [Fact]
    public void ClientIpAddress_DomainService_NeverTheConnections()
    {
        var http = Request([C(InternalCaller.ClientClaim, "internal.gadget-service")]);
        http.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.99");

        Assert.Null(Domain(http).ClientIpAddress);
    }

    // A test host sets the feature to stand in for the context-header middleware, and is believed as it would be.
    [Fact]
    public void Everything_DomainService_SetThroughTheFeature_IsWhatIContextReports()
    {
        var http = Request([C(InternalCaller.ClientClaim, "internal.gadget-service")]);
        http.Features.Set<IVerifiedContextFeature>(new VerifiedContextFeature
        {
            Context = new VerifiedContext(
                Organization,
                Person,
                null,
                new ContextValue { DeviceIdentifier = "device-one", Credential = CallerCredential.User },
                "a-context-token",
                ContextToken.Delegated),
        });

        IContext context = Domain(http);

        Assert.Equal(Organization, context.OrganizationId);
        Assert.Equal(Person, context.UserId);
        Assert.Null(context.ProviderId);
        Assert.Equal("device-one", context.DeviceIdentifier);
        Assert.Equal(CallerCredential.User, context.Credential);
    }

    // The calling service's own token names nobody the call is about: only its context token does.
    [Fact]
    public void Everything_DomainService_TheContextTokens_NotTheCallersClaims()
    {
        var http = Called();
        http.User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                C(InternalCaller.ClientClaim, "internal.gadget-service"),
                C("sub", Guid.NewGuid().ToString()),
                C("organization", Guid.NewGuid().ToString()),
                C("organizations", Guid.NewGuid().ToString()),
            ],
            "Bearer"));

        var context = Domain(http);

        Assert.Equal(Person, context.UserId);
        Assert.Equal(Organization, context.OrganizationId);
        Assert.Equal([Organization, OtherOrganization], context.UserOrganizationIds);
    }

    // A Send's token, addressed to the platform as well as to Password Manager, is no service's.
    [Fact]
    public void Everything_DomainService_FromASendsToken_IsEmpty()
    {
        var http = Called();
        http.User = new ClaimsPrincipal(new ClaimsIdentity(
            [C(SendCredential.Claim, "a-send-id"), C("client_sub", "send:a-send-id")],
            "Bearer"));

        AssertEmpty(Domain(http));
    }

    // The device type is the context token's, even where it carries none.
    [Fact]
    public void DeviceType_DomainService_NeverTheClientsHeader()
    {
        var http = Request([C(InternalCaller.ClientClaim, "internal.gadget-service")]);
        ContextHeaders.Keep(http, new VerifiedContext(Organization, null, null, new ContextValue(), "a-context-token", ContextToken.Asserted));
        http.Request.Headers["Device-Type"] = "9";

        Assert.Null(Domain(http).DeviceType);
    }

    [Fact]
    public void Everything_NoRequest_IsTheScopes()
    {
        var scoped = new StatedContext
        {
            OrganizationId = Organization,
            UserId = Person,
            ProviderId = Provider,
            ClientIpAddress = "192.0.2.10",
            DeviceType = "9",
            DeviceIdentifier = "device-one",
            Credential = CallerCredential.System,
            RecordedUserId = Person,
            RecordedProviderId = Provider,
            UserOrganizationIds = [Organization],
        };

        using (ContextScope.Begin(scoped))
        {
            foreach (var context in new[] { Domain(null), Product(null) })
            {
                Assert.Equal(Organization, context.OrganizationId);
                Assert.Equal(Person, context.UserId);
                Assert.Equal(Provider, context.ProviderId);
                Assert.Equal("192.0.2.10", context.ClientIpAddress);
                Assert.Equal("9", context.DeviceType);
                Assert.Equal("device-one", context.DeviceIdentifier);
                Assert.Equal(CallerCredential.System, context.Credential);
                Assert.Equal(Person, context.RecordedUserId);
                Assert.Equal(Provider, context.RecordedProviderId);
                Assert.Equal([Organization], context.UserOrganizationIds);
            }
        }
    }

    [Fact]
    public void Everything_NoRequestAndNoScope_IsEmpty()
    {
        AssertEmpty(Domain(null));
        AssertEmpty(Product(null));
    }

    // Honouring a scope inside a request would let code substitute an organization the caller never named.
    [Fact]
    public void Everything_DuringARequest_IgnoresAnyScope()
    {
        using (ContextScope.Begin(new StatedContext { OrganizationId = OtherOrganization, UserId = Person }))
        {
            AssertEmpty(Domain(Request()));
            AssertEmpty(Product(Request()));
            Assert.Equal(Organization, Domain(Called()).OrganizationId);
        }
    }

    [Fact]
    public void IsEvent_NoRequest_InAnEventsScope_True()
    {
        using (ContextScope.BeginForEvent(new StatedContext { OrganizationId = Organization, UserId = Person }))
        {
            foreach (var context in new[] { Domain(null), Product(null) })
            {
                Assert.True(context.IsEvent);
                Assert.Null(context.UserId);
                Assert.Equal(Person, context.RecordedUserId);
            }
        }

        Assert.False(Domain(null).IsEvent);
    }

    [Fact]
    public void IsEvent_NoRequest_InAScopeThatIsNotAnEvents_False()
    {
        using (ContextScope.Begin(new StatedContext { OrganizationId = Organization, UserId = Person }))
        {
            Assert.False(Domain(null).IsEvent);
            Assert.False(Product(null).IsEvent);
        }
    }

    [Fact]
    public void IsEvent_DuringARequest_False_WhateverTheScope()
    {
        using (ContextScope.BeginForEvent(new StatedContext { OrganizationId = Organization, UserId = Person }))
        {
            Assert.False(Domain(Called()).IsEvent);
            Assert.False(Domain(Request()).IsEvent);
            Assert.False(Product(Request()).IsEvent);
        }
    }

    [Fact]
    public void Owners_ProductService_AreTheSessionsClaims_NotTheHeaders()
    {
        var http = Request([C("sub", Person.ToString()), C("organization", Organization.ToString())]);
        http.Request.Headers[BitwardenHeaders.Organization] = OtherOrganization.ToString();
        http.Request.Headers[BitwardenHeaders.User] = Guid.NewGuid().ToString();

        var context = Product(http);

        Assert.Equal(Organization, context.OrganizationId);
        Assert.Equal(Person, context.UserId);
    }

    [Fact]
    public void Owners_ProductService_Unauthenticated_None()
    {
        var context = Product(Request(
            [C("sub", Person.ToString()), C("organization", Organization.ToString()), C("provider", Provider.ToString())],
            authenticated: false));

        Assert.Null(context.OrganizationId);
        Assert.Null(context.UserId);
        Assert.Null(context.ProviderId);
        Assert.Null(context.Credential);
    }

    [Fact]
    public void UserId_ProductService_NoSession_NotTheHeader()
    {
        var http = new DefaultHttpContext();
        http.Request.Headers[BitwardenHeaders.User] = Person.ToString();

        Assert.Null(Product(http).UserId);
    }

    [Fact]
    public void UserId_ProductService_ASubjectThatIsNotAnIdentifier_None()
    {
        Assert.Null(Product(Request([C("sub", "not-a-person")])).UserId);
    }

    [Fact]
    public void ProviderId_ProductService_IsAProviderSessionsClaim()
    {
        var http = Request([C("sub", Person.ToString()), C("provider", Provider.ToString())]);
        http.Request.Headers[BitwardenHeaders.Provider] = Guid.NewGuid().ToString();
        http.Request.Headers[BitwardenHeaders.Context] = $$"""{"v":1,"recordedProvider":"{{Guid.NewGuid()}}"}""";

        var context = Product(http);

        Assert.Equal(Provider, context.ProviderId);
        Assert.Null(context.RecordedProviderId);
    }

    [Fact]
    public void ProviderId_ProductService_ASessionForAClientOrganization_IsNone_AndRecordedAsTheProvider()
    {
        var context = Product(Request(
            [C("sub", Person.ToString()), C("organization", Organization.ToString()), C("provider", Provider.ToString())]));

        Assert.Equal(Organization, context.OrganizationId);
        Assert.Null(context.ProviderId);
        Assert.Equal(Provider, context.RecordedProviderId);
    }

    [Fact]
    public void Credential_ProductService_APersonsSession_User()
    {
        Assert.Equal(
            CallerCredential.User,
            Product(Request([C("sub", Person.ToString()), C("organization", Organization.ToString())])).Credential);
    }

    [Theory]
    [InlineData("ServiceAccount")]
    [InlineData("AccessConnector")]
    public void Credential_ProductService_AMachinesToken_Machine(string type)
    {
        Assert.Equal(
            CallerCredential.Machine,
            Product(Request([C(FlagSubject.TypeClaim, type), C("organization", Organization.ToString())])).Credential);
    }

    [Fact]
    public void Credential_ProductService_AnOrganizationsKey_Organization()
    {
        Assert.Equal(CallerCredential.Organization, Product(Request(OrganizationKey())).Credential);
    }

    // The key names its organization in client_sub alone: it carries no organization claim.
    [Fact]
    public void OrganizationId_ProductService_AnOrganizationsKey_ItsOrganization()
    {
        Assert.Equal(Organization, Product(Request(OrganizationKey())).OrganizationId);
    }

    [Fact]
    public void Credential_ProductService_ASendsToken_None()
    {
        Assert.Null(Product(Request([C(SendCredential.Claim, "a-send-id")])).Credential);
    }

    [Fact]
    public void Credential_ProductService_ASendsTokenWithASub_None()
    {
        Assert.Null(Product(Request(
        [
            C(FlagSubject.TypeClaim, FlagSubject.SendType),
            C("sub", "send:a-send-id"),
            C(SendCredential.Claim, "a-send-id"),
        ])).Credential);
    }

    [Fact]
    public void OrganizationId_ProductService_AnAllZeroOrganization_None()
    {
        Assert.Null(Product(Request([C("sub", Person.ToString()), C("organization", Guid.Empty.ToString())])).OrganizationId);
    }

    [Fact]
    public void ProviderId_ProductService_AnAllZeroProvider_None()
    {
        Assert.Null(Product(Request([C("sub", Person.ToString()), C("provider", Guid.Empty.ToString())])).ProviderId);
    }

    [Fact]
    public void UserId_ProductService_AnAllZeroSub_None()
    {
        Assert.Null(Product(Request([C("sub", Guid.Empty.ToString())])).UserId);
    }

    [Fact]
    public void UserId_ProductService_AnIdentityOfAnotherAuthenticationType_None()
    {
        var http = Request([C("sub", Person.ToString())]);
        http.User = new ClaimsPrincipal(new ClaimsIdentity(http.User.Claims, "Cookies"));

        Assert.Null(Product(http).UserId);
    }

    [Fact]
    public void RecordedUserId_ProductService_Never()
    {
        var http = Request([C("sub", Person.ToString())]);
        http.Request.Headers[BitwardenHeaders.Context] = $$"""{"v":1,"credential":"SYSTEM","recordedUser":"{{Person}}"}""";

        var context = Product(http);

        Assert.Null(context.RecordedUserId);
        Assert.Equal(CallerCredential.User, context.Credential);
    }

    [Fact]
    public void UserOrganizationIds_ProductService_TheSessionsOrganizations_IdentifiersOnlyAndEachOnce()
    {
        var context = Product(Request(
        [
            C("sub", Person.ToString()),
            C("organizations", Organization.ToString()),
            C("organizations", "not-an-identifier"),
            C("organizations", Guid.Empty.ToString()),
            C("organizations", OtherOrganization.ToString()),
            C("organizations", Organization.ToString()),
        ]));

        Assert.Equal([Organization, OtherOrganization], context.UserOrganizationIds);
    }

    [Fact]
    public void UserOrganizationIds_ProductService_NoneListed_Null()
    {
        var http = Request([C("sub", Person.ToString()), C("organizations", "not-an-identifier")]);
        http.Request.Headers[BitwardenHeaders.Context] = $$"""{"v":1,"organizations":["{{Organization}}"]}""";

        Assert.Null(Product(http).UserOrganizationIds);
    }

    // The organizations a token lists are its flag subject's, whoever it names, as the server reads them from the claims
    // alone; a token naming nobody lists none.
    [Fact]
    public void UserOrganizationIds_ProductService_WithoutAPerson_TheTokensList()
    {
        Assert.Equal([Organization], Product(Request([C("organizations", Organization.ToString())])).UserOrganizationIds);
        Assert.Null(Product(Request([C("client_id", "installation.x")])).UserOrganizationIds);
    }

    // The client does not choose the address an audit record gives it.
    [Fact]
    public void ClientIpAddress_ProductService_IsTheConnections_NotAHeader()
    {
        var http = Request();
        http.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");
        http.Request.Headers["X-Forwarded-For"] = "198.51.100.7";
        http.Request.Headers[BitwardenHeaders.Context] = """{"v":1,"clientIp":"198.51.100.7"}""";

        Assert.Equal("192.0.2.10", Product(http).ClientIpAddress);
    }

    [Fact]
    public void ClientIpAddress_ProductService_AnIPv4AddressCarriedInIPv6_IsTheIPv4Address()
    {
        var http = Request();
        http.Connection.RemoteIpAddress = IPAddress.Parse("::ffff:192.0.2.10");

        Assert.Equal("192.0.2.10", Product(http).ClientIpAddress);
    }

    [Fact]
    public void ClientIpAddress_ProductService_NoConnectionAddress_None()
    {
        var http = Request();
        http.Request.Headers[BitwardenHeaders.Context] = """{"v":1,"clientIp":"198.51.100.7"}""";

        Assert.Null(Product(http).ClientIpAddress);
    }

    [Fact]
    public void DeviceType_ProductService_TheHeaderBeforeTheClaim()
    {
        var http = Request([C("devicetype", "7")]);
        http.Request.Headers["Device-Type"] = "9";

        Assert.Equal("9", Product(http).DeviceType);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("chrome")]
    [InlineData("256")]
    [InlineData("-1")]
    public void DeviceType_ProductService_NoNumberInTheHeader_TheClaim(string? header)
    {
        var http = Request([C("devicetype", "7")]);
        if (header is not null)
        {
            http.Request.Headers["Device-Type"] = header;
        }

        Assert.Equal("7", Product(http).DeviceType);
    }

    [Fact]
    public void DeviceType_ProductService_NeitherANumber_None()
    {
        var http = Request([C("devicetype", "a device type that is a paragraph")]);
        http.Request.Headers["Device-Type"] = "chrome";

        Assert.Null(Product(http).DeviceType);
    }

    [Fact]
    public void DeviceType_ProductService_UnauthenticatedClaim_None()
    {
        Assert.Null(Product(Request([C("devicetype", "7")], authenticated: false)).DeviceType);
    }

    [Fact]
    public void DeviceIdentifier_ProductService_TheSessionsSignedClaimBeforeTheHeader()
    {
        var http = Request([C("device", "signed-device")]);
        http.Request.Headers["Device-Identifier"] = "header-device";

        Assert.Equal("signed-device", Product(http).DeviceIdentifier);
    }

    [Fact]
    public void DeviceIdentifier_ProductService_TheHeaderWhereTheSessionNamesNone()
    {
        var http = Request();
        http.Request.Headers["Device-Identifier"] = "header-device:1_a";

        Assert.Equal("header-device:1_a", Product(http).DeviceIdentifier);
    }

    // Dropped rather than stripped: an identifier with characters removed names some other device.
    [Theory]
    [InlineData("device one")]
    [InlineData("device\" && !userId:x")]
    [InlineData("an-identifier-that-is-longer-than-the-fifty-characters-a-device-may-have")]
    public void DeviceIdentifier_ProductService_NotOneAPushTagAdmits_Dropped(string value)
    {
        var http = Request();
        http.Request.Headers["Device-Identifier"] = value;

        Assert.Null(Product(http).DeviceIdentifier);
    }

    [Fact]
    public void Subject_IsTheAuthenticatedSessionsPerson()
    {
        Assert.Equal(Person, CurrentContext.Subject(Request([C("sub", Person.ToString())])));
        Assert.Null(CurrentContext.Subject(Request([C("sub", Person.ToString())], authenticated: false)));
        Assert.Null(CurrentContext.Subject(Request()));
    }
}
