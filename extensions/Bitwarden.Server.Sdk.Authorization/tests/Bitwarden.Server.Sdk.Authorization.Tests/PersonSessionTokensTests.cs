using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// A product service accepts only a token naming a person, failing any other at authentication, except a credential
/// an operation declares it accepts; and keeps whatever validation was configured before it.
/// </summary>
public sealed class PersonSessionTokensTests
{
    private static readonly AuthenticationScheme Scheme =
        new(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler));

    private const string NamesNoPerson = "The token names no person, and this is a product service, called by people.";

    private static JwtBearerOptions Configured(JwtBearerEvents? events = null)
    {
        var options = new JwtBearerOptions { Events = events! };
        new PersonSessionTokens(new TestServiceIdentity(isProductService: true)).PostConfigure(JwtBearerDefaults.AuthenticationScheme, options);
        return options;
    }

    private static async Task<TokenValidatedContext> Validate(
        JwtBearerOptions options, IEnumerable<Claim> claims, params object[] metadata)
    {
        var http = new DefaultHttpContext();
        http.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), "operation"));
        var validated = new TokenValidatedContext(http, Scheme, options)
        {
            Principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")),
        };

        await options.Events.OnTokenValidated(validated);
        return validated;
    }

    private static Claim Subject(string value) => new("sub", value);

    private static readonly Guid Organization = new("0c000000-0000-4000-8000-00000000000c");

    /// <summary>
    /// An organization's API key, as the server's Identity issues it: its client, its organization as the client's
    /// subject (<c>client_sub</c>) and type (<c>client_type</c>), no person.
    /// </summary>
    private static Claim[] OrganizationKey() =>
        [
            new Claim("client_id", $"organization.{Organization}"),
            new Claim("client_sub", Organization.ToString()),
            new Claim("client_type", "Organization"),
        ];

    /// <summary>
    /// A Send's token, as Identity mints it: typed Send, its sub naming the Send.
    /// </summary>
    private static Claim[] SendToken() =>
        [
            new Claim(FlagSubject.TypeClaim, FlagSubject.SendType),
            Subject("send:5e4d0000-0000-4000-8000-000000000001"),
            new Claim(SendCredential.Claim, "5e4d0000-0000-4000-8000-000000000001"),
        ];

    // A scheme taking its events from EventsType ignores Events, where the check is, so it is refused rather than skipped.
    [Fact]
    public void EventsType_AtAProductService_Refused()
    {
        var options = new JwtBearerOptions { EventsType = typeof(JwtBearerEvents) };

        var refusal = Assert.Throws<InvalidOperationException>(() =>
            new PersonSessionTokens(new TestServiceIdentity(isProductService: true))
                .PostConfigure(JwtBearerDefaults.AuthenticationScheme, options));

        Assert.Equal(PersonSessionTokens.EventsTypeRefused, refusal.Message);
    }

    [Fact]
    public void EventsType_AtADomainService_Allowed()
    {
        var options = new JwtBearerOptions { EventsType = typeof(JwtBearerEvents) };

        new PersonSessionTokens(new TestServiceIdentity(isProductService: false))
            .PostConfigure(JwtBearerDefaults.AuthenticationScheme, options);

        Assert.Equal(typeof(JwtBearerEvents), options.EventsType);
    }

    [Fact]
    public async Task ATokenNamingAPerson_Accepted()
    {
        var validated = await Validate(Configured(), [Subject(Guid.NewGuid().ToString())]);

        Assert.Null(validated.Result);
    }

    [Theory]
    [InlineData("internal.some-service")]
    [InlineData("send:5e4d0000-0000-4000-8000-000000000001")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("")]
    [InlineData(null)]
    public async Task ATokenNamingNoPerson_Failed(string? subject)
    {
        var validated = await Validate(Configured(), subject is null ? [] : [Subject(subject)]);

        Assert.False(validated.Result!.Succeeded);
        Assert.Equal(NamesNoPerson, validated.Result.Failure!.Message);
    }

    [Theory]
    [InlineData("ServiceAccount")]
    [InlineData("AccessConnector")]
    [InlineData("Send")]
    [InlineData("Organization")]
    [InlineData("Installation")]
    public async Task AGuidSubOnATokenOfAnotherKind_Failed(string type)
    {
        var validated = await Validate(
            Configured(), [Subject(Guid.NewGuid().ToString()), new Claim(FlagSubject.TypeClaim, type)]);

        Assert.False(validated.Result!.Succeeded);
        Assert.Equal(NamesNoPerson, validated.Result.Failure!.Message);
    }

    [Fact]
    public async Task ATokenTypedUser_NamingAPerson_Accepted()
    {
        var validated = await Validate(
            Configured(), [Subject(Guid.NewGuid().ToString()), new Claim(FlagSubject.TypeClaim, "User")]);

        Assert.Null(validated.Result);
    }

    [Fact]
    public async Task AnOrganizationCredential_WhereDeclared_Accepted()
    {
        var validated = await Validate(
            Configured(), OrganizationKey(), new AcceptsOrganizationCredentialAttribute("api.organization"));

        Assert.Null(validated.Result);
    }

    [Fact]
    public async Task AnOrganizationCredential_WhereNotDeclared_Failed()
    {
        var validated = await Validate(Configured(), OrganizationKey());

        Assert.False(validated.Result!.Succeeded);
        Assert.Equal(NamesNoPerson, validated.Result.Failure!.Message);
    }

    [Fact]
    public async Task AnOrganizationCredential_WhereASendCredentialIsDeclared_Failed()
    {
        var validated = await Validate(
            Configured(), OrganizationKey(), new AcceptsSendCredentialAttribute());

        Assert.False(validated.Result!.Succeeded);
        Assert.Equal(NamesNoPerson, validated.Result.Failure!.Message);
    }

    [Theory]
    [InlineData("ServiceAccount")]
    [InlineData("AccessConnector")]
    public async Task AMachinesTokenNamingAnOrganization_WhereAnOrganizationCredentialIsDeclared_Accepted(string type)
    {
        var validated = await Validate(
            Configured(),
            [new Claim(FlagSubject.TypeClaim, type), new Claim("organization", Organization.ToString())],
            new AcceptsOrganizationCredentialAttribute("api.organization"));

        Assert.Null(validated.Result);
    }

    [Fact]
    public async Task AMachinesTokenNamingAnOrganization_WhereNotDeclared_Failed()
    {
        var validated = await Validate(
            Configured(),
            [new Claim(FlagSubject.TypeClaim, FlagSubject.ServiceAccountType), new Claim("organization", Organization.ToString())]);

        Assert.False(validated.Result!.Succeeded);
        Assert.Equal(NamesNoPerson, validated.Result.Failure!.Message);
    }

    [Fact]
    public async Task AnUntypedTokenNamingAnOrganizationWithoutItsClient_WhereAnOrganizationCredentialIsDeclared_Failed()
    {
        var validated = await Validate(
            Configured(),
            [new Claim("client_id", "web"), new Claim("organization", Organization.ToString())],
            new AcceptsOrganizationCredentialAttribute("api.organization"));

        Assert.False(validated.Result!.Succeeded);
        Assert.Equal(NamesNoPerson, validated.Result.Failure!.Message);
    }

    [Fact]
    public async Task ASendCredential_WhereDeclared_Accepted()
    {
        var validated = await Validate(Configured(), SendToken(), new AcceptsSendCredentialAttribute());

        Assert.Null(validated.Result);
    }

    [Fact]
    public async Task ASendIdOnATokenNotTypedSend_WhereASendCredentialIsDeclared_Failed()
    {
        var validated = await Validate(
            Configured(),
            [new Claim(SendCredential.Claim, "5e4d0000-0000-4000-8000-000000000001")],
            new AcceptsSendCredentialAttribute());

        Assert.False(validated.Result!.Succeeded);
        Assert.Equal(NamesNoPerson, validated.Result.Failure!.Message);
    }

    [Fact]
    public async Task ASendCredential_WhereNotDeclared_Failed()
    {
        var validated = await Validate(
            Configured(),
            SendToken(),
            new AcceptsOrganizationCredentialAttribute("api.organization"));

        Assert.False(validated.Result!.Succeeded);
        Assert.Equal(NamesNoPerson, validated.Result.Failure!.Message);
    }

    [Fact]
    public async Task ThePreviousHandler_RunsFirst()
    {
        var ran = false;
        var options = Configured(new JwtBearerEvents { OnTokenValidated = _ => { ran = true; return Task.CompletedTask; } });

        await Validate(options, [Subject(Guid.NewGuid().ToString())]);

        Assert.True(ran);
    }

    [Fact]
    public async Task AnEarlierRefusal_Stands()
    {
        var options = Configured(new JwtBearerEvents
        {
            OnTokenValidated = validated =>
            {
                validated.Fail("Refused earlier.");
                return Task.CompletedTask;
            },
        });

        var validated = await Validate(options, [Subject(Guid.NewGuid().ToString())]);

        Assert.False(validated.Result!.Succeeded);
        Assert.Equal("Refused earlier.", validated.Result.Failure!.Message);
    }

    [Fact]
    public async Task AnEarlierSuccess_OfATokenNamingNoPerson_Failed()
    {
        var options = Configured(new JwtBearerEvents
        {
            OnTokenValidated = validated =>
            {
                validated.Success();
                return Task.CompletedTask;
            },
        });

        var validated = await Validate(options, OrganizationKey());

        Assert.False(validated.Result!.Succeeded);
        Assert.Equal(NamesNoPerson, validated.Result.Failure!.Message);
    }

    [Fact]
    public async Task AnEarlierSuccess_OfATokenNamingAPerson_Stands()
    {
        var options = Configured(new JwtBearerEvents
        {
            OnTokenValidated = validated =>
            {
                validated.Success();
                return Task.CompletedTask;
            },
        });

        var validated = await Validate(options, [Subject(Guid.NewGuid().ToString())]);

        Assert.True(validated.Result!.Succeeded);
    }

    [Fact]
    public async Task NoEventsConfigured_AddsItsOwn()
    {
        var validated = await Validate(Configured(events: null), []);

        Assert.False(validated.Result!.Succeeded);
        Assert.Equal(NamesNoPerson, validated.Result.Failure!.Message);
    }

    // A domain service is called with services' tokens, never a person's session: the check isn't added there.
    [Fact]
    public void ADomainService_LeftAlone()
    {
        var options = new JwtBearerOptions();
        var events = options.Events;

        new PersonSessionTokens(new TestServiceIdentity(isProductService: false))
            .PostConfigure(JwtBearerDefaults.AuthenticationScheme, options);

        Assert.Same(events, options.Events);
    }

    [Fact]
    public void AnotherScheme_LeftAlone()
    {
        var events = new JwtBearerEvents();
        var before = events.OnTokenValidated;
        var options = new JwtBearerOptions { Events = events };

        new PersonSessionTokens(new TestServiceIdentity(isProductService: true)).PostConfigure("another-scheme", options);

        Assert.Same(before, options.Events.OnTokenValidated);
    }
}
