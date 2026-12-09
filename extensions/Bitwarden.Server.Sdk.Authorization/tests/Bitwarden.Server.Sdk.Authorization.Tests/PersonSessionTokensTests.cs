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

    private const string EventsRefused =
        "A product service's Bearer scheme refuses a token that names no person in JwtBearerOptions.Events.OnMessageReceived, "
        + "OnTokenValidated and OnAuthenticationFailed. The scheme skips that check when JwtBearerOptions.EventsType is set, "
        + "or when Events is a subclass that overrides MessageReceived, TokenValidated or AuthenticationFailed. Leave "
        + "EventsType unset, override none of them, and put your own token handling in those callbacks on Events: the "
        + "check runs after them.";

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

        // As the bearer handler calls it: through the virtual TokenValidated, which calls OnTokenValidated.
        await options.Events.TokenValidated(validated);
        return validated;
    }

    /// <summary>
    /// Raises MessageReceived as the bearer handler does, with the given claims as the principal a callback may accept.
    /// </summary>
    private static async Task<MessageReceivedContext> Receive(
        JwtBearerOptions options, IEnumerable<Claim> claims, params object[] metadata)
    {
        var http = new DefaultHttpContext();
        http.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), "operation"));
        var received = new MessageReceivedContext(http, Scheme, options)
        {
            Principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")),
        };

        await options.Events.MessageReceived(received);
        return received;
    }

    /// <summary>
    /// Raises AuthenticationFailed as the bearer handler does when a token fails validation, with the given claims as
    /// the principal a callback may accept.
    /// </summary>
    private static async Task<AuthenticationFailedContext> FailValidation(
        JwtBearerOptions options, IEnumerable<Claim> claims, params object[] metadata)
    {
        var http = new DefaultHttpContext();
        http.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), "operation"));
        var failed = new AuthenticationFailedContext(http, Scheme, options)
        {
            Exception = new InvalidOperationException("The token failed validation."),
            Principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")),
        };

        await options.Events.AuthenticationFailed(failed);
        return failed;
    }

    private static JwtBearerOptions AcceptingOnAuthenticationFailed() => Configured(new JwtBearerEvents
    {
        OnAuthenticationFailed = failed =>
        {
            failed.Success();
            return Task.CompletedTask;
        },
    });

    /// <summary>
    /// Options whose OnMessageReceived accepts whatever principal it is given with Success(), which ends
    /// authentication before any token is read.
    /// </summary>
    private static JwtBearerOptions AcceptingOnMessageReceived() => Configured(new JwtBearerEvents
    {
        OnMessageReceived = received =>
        {
            received.Success();
            return Task.CompletedTask;
        },
    });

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

        Assert.Equal(EventsRefused, refusal.Message);
    }

    // The scheme calls OnTokenValidated only from JwtBearerEvents.TokenValidated, so events overriding it would skip the
    // check: they are refused rather than skipped.
    [Fact]
    public void EventsOverridingTokenValidated_AtAProductService_Refused()
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => Configured(new AcceptsEveryToken()));

        Assert.Equal(EventsRefused, refusal.Message);
    }

    [Fact]
    public void EventsOverridingTokenValidatedFurtherDown_AtAProductService_Refused()
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => Configured(new ChallengesTooAndAcceptsEveryToken()));

        Assert.Equal(EventsRefused, refusal.Message);
    }

    // The scheme calls OnMessageReceived only from JwtBearerEvents.MessageReceived, so events overriding it could accept
    // a principal with Success() where the check never sees it: they are refused rather than skipped.
    [Fact]
    public void EventsOverridingMessageReceived_AtAProductService_Refused()
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => Configured(new AcceptsEveryMessage()));

        Assert.Equal(EventsRefused, refusal.Message);
    }

    // The scheme calls OnAuthenticationFailed only from JwtBearerEvents.AuthenticationFailed, so events overriding it
    // could accept a failed token's principal with Success() where the check never sees it: they are refused.
    [Fact]
    public void EventsOverridingAuthenticationFailed_AtAProductService_Refused()
    {
        var refusal = Assert.Throws<InvalidOperationException>(() => Configured(new AcceptsEveryFailedToken()));

        Assert.Equal(EventsRefused, refusal.Message);
    }

    // Events that override something else still reach OnTokenValidated, so the check is added and runs.
    [Fact]
    public async Task EventsOverridingAnotherEvent_TheCheckRuns()
    {
        var validated = await Validate(Configured(new Challenges()), OrganizationKey());

        Assert.Equal(NamesNoPerson, validated.Result?.Failure?.Message);
    }

    // A method that hides TokenValidated with new is never called by the scheme, which calls the virtual one.
    [Fact]
    public async Task EventsHidingTokenValidated_TheCheckRuns()
    {
        var validated = await Validate(Configured(new HidesTokenValidated()), OrganizationKey());

        Assert.Equal(NamesNoPerson, validated.Result?.Failure?.Message);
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

    // Success() in OnMessageReceived ends authentication before the token is validated, so OnTokenValidated never
    // runs: the principal that callback set is checked there instead.
    [Fact]
    public async Task ASuccessOnMessageReceived_OfAPrincipalNamingNoPerson_Failed()
    {
        var received = await Receive(AcceptingOnMessageReceived(), OrganizationKey());

        Assert.False(received.Result!.Succeeded);
        Assert.Equal(NamesNoPerson, received.Result.Failure!.Message);
    }

    [Fact]
    public async Task ASuccessOnMessageReceived_OfAPrincipalNamingAPerson_Stands()
    {
        var received = await Receive(AcceptingOnMessageReceived(), [Subject(Guid.NewGuid().ToString())]);

        Assert.True(received.Result!.Succeeded);
    }

    [Fact]
    public async Task ASuccessOnMessageReceived_OfAnOrganizationCredentialTheOperationAccepts_Stands()
    {
        var received = await Receive(
            AcceptingOnMessageReceived(), OrganizationKey(), new AcceptsOrganizationCredentialAttribute("api.organization"));

        Assert.True(received.Result!.Succeeded);
    }

    [Fact]
    public async Task ASuccessOnMessageReceived_OfASendTheOperationAccepts_Stands()
    {
        var received = await Receive(AcceptingOnMessageReceived(), SendToken(), new AcceptsSendCredentialAttribute());

        Assert.True(received.Result!.Succeeded);
    }

    // A callback that only finds the token leaves the answer to validation, where the check runs as usual.
    [Fact]
    public async Task OnMessageReceivedWithoutAnAnswer_LeftAlone()
    {
        var options = Configured(new JwtBearerEvents
        {
            OnMessageReceived = received =>
            {
                received.Token = "from-elsewhere";
                return Task.CompletedTask;
            },
        });

        var received = await Receive(options, OrganizationKey());

        Assert.Null(received.Result);
        Assert.Equal("from-elsewhere", received.Token);
    }

    [Fact]
    public async Task ARefusalOnMessageReceived_Stands()
    {
        var options = Configured(new JwtBearerEvents
        {
            OnMessageReceived = received =>
            {
                received.Fail("Refused earlier.");
                return Task.CompletedTask;
            },
        });

        var received = await Receive(options, [Subject(Guid.NewGuid().ToString())]);

        Assert.False(received.Result!.Succeeded);
        Assert.Equal("Refused earlier.", received.Result.Failure!.Message);
    }

    // Success() in OnAuthenticationFailed authenticates a token that failed validation, and OnTokenValidated never ran
    // for it: the principal that callback set is checked there instead.
    [Fact]
    public async Task ASuccessOnAuthenticationFailed_OfAPrincipalNamingNoPerson_Failed()
    {
        var failed = await FailValidation(AcceptingOnAuthenticationFailed(), OrganizationKey());

        Assert.False(failed.Result!.Succeeded);
        Assert.Equal(NamesNoPerson, failed.Result.Failure!.Message);
    }

    [Fact]
    public async Task ASuccessOnAuthenticationFailed_OfAPrincipalNamingAPerson_Stands()
    {
        var failed = await FailValidation(AcceptingOnAuthenticationFailed(), [Subject(Guid.NewGuid().ToString())]);

        Assert.True(failed.Result!.Succeeded);
    }

    // A callback that leaves the failure alone gets the handler's own failure, untouched.
    [Fact]
    public async Task OnAuthenticationFailedWithoutAnAnswer_LeftAlone()
    {
        var failed = await FailValidation(Configured(), OrganizationKey());

        Assert.Null(failed.Result);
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

    private class AcceptsEveryToken : JwtBearerEvents
    {
        public override Task TokenValidated(TokenValidatedContext context)
        {
            context.Success();
            return Task.CompletedTask;
        }
    }

    private sealed class AcceptsEveryMessage : JwtBearerEvents
    {
        public override Task MessageReceived(MessageReceivedContext context)
        {
            context.Success();
            return Task.CompletedTask;
        }
    }

    private sealed class AcceptsEveryFailedToken : JwtBearerEvents
    {
        public override Task AuthenticationFailed(AuthenticationFailedContext context)
        {
            context.Success();
            return Task.CompletedTask;
        }
    }

    private sealed class ChallengesTooAndAcceptsEveryToken : AcceptsEveryToken
    {
        public override Task Challenge(JwtBearerChallengeContext context) => Task.CompletedTask;
    }

    private sealed class Challenges : JwtBearerEvents
    {
        public override Task Challenge(JwtBearerChallengeContext context) => Task.CompletedTask;
    }

    private sealed class HidesTokenValidated : JwtBearerEvents
    {
        public new Task TokenValidated(TokenValidatedContext context)
        {
            context.Success();
            return Task.CompletedTask;
        }
    }
}
