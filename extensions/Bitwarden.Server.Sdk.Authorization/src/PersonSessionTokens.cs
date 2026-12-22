using System.Reflection;
using System.Security.Claims;
using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// Accepts only tokens that name a person, in a product service.
/// </summary>
/// <remarks>
/// <para>
/// In such a service the acting user is the token's <c>sub</c>, so a token without one (a
/// service's own credential, or anything else issued to no person) has nobody to act for. It is
/// failed at authentication rather than at authorization, so the caller is told <c>401</c>: the
/// credential is not one this service accepts, which is a different answer from "you may not".
/// </para>
/// <para>
/// A person's token is one <see cref="TokenClients"/> reads as a person's: no <c>type</c> but <c>User</c>, and a
/// <c>sub</c> that is an identifier, never all zeros. Anything else is failed the same way: a machine account's, an
/// access connector's or a Send's token is never taken for a person's because it also carries a <c>sub</c>.
/// </para>
/// <para>
/// The exceptions are an operation marked <see cref="AcceptsSendCredentialAttribute"/>, which takes a
/// token minted for one Send's link, and an operation marked <see cref="AcceptsOrganizationCredentialAttribute"/>,
/// which also accepts an organization credential: an organization's API key, or a machine account's or access
/// connector's token (<see cref="OrganizationCredential.Of"/>). Routing has chosen the endpoint before authentication
/// runs, so the declaration is read from it; any other operation refuses that token.
/// </para>
/// <para>
/// Applied after every other configuration of the scheme, including a test host's, and wrapping
/// whatever <see cref="JwtBearerEvents.OnTokenValidated"/> was already there rather than
/// replacing it. A refusal that callback gave stands. A token it accepted is still checked here. The same check wraps
/// <see cref="JwtBearerEvents.OnMessageReceived"/> and <see cref="JwtBearerEvents.OnAuthenticationFailed"/>: a
/// callback there that calls <c>Success()</c> ends authentication without a validated token, so the principal it set is
/// checked there instead. The scheme calls those callbacks only through <see cref="JwtBearerEvents.MessageReceived"/>,
/// <see cref="JwtBearerEvents.TokenValidated"/> and <see cref="JwtBearerEvents.AuthenticationFailed"/>, and never when
/// its events come from
/// <see cref="Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions.EventsType"/> or from a subclass that
/// overrides any of them. The check could never run there, so such a product service is stopped as the host starts
/// (<see cref="PersonSessionTokensCheck"/>).
/// </para>
/// </remarks>
/// <param name="identity">Which service this is: only a product service is called with a person's session.</param>
internal sealed class PersonSessionTokens(IServiceIdentity identity) : IPostConfigureOptions<JwtBearerOptions>
{
    /// <summary>
    /// Why a token was failed, for the log. Never shown to the caller.
    /// </summary>
    internal const string Failure = "The token names no person, and this is a product service, called by people.";

    /// <summary>
    /// Why a product service's Bearer scheme was refused.
    /// </summary>
    internal const string EventsRefused =
        "A product service's Bearer scheme refuses a token that names no person in JwtBearerOptions.Events.OnMessageReceived, "
        + "OnTokenValidated and OnAuthenticationFailed. The scheme skips that check when JwtBearerOptions.EventsType is set, "
        + "or when Events is a subclass that overrides MessageReceived, TokenValidated or AuthenticationFailed. Leave "
        + "EventsType unset, override none of them, and put your own token handling in those callbacks on Events: the "
        + "check runs after them.";

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">
    /// A product service's Bearer scheme sets <c>EventsType</c>, or its <c>Events</c> overrides <c>MessageReceived</c>,
    /// <c>TokenValidated</c> or <c>AuthenticationFailed</c>.
    /// </exception>
    public void PostConfigure(string? name, JwtBearerOptions options)
    {
        if (name != JwtBearerDefaults.AuthenticationScheme || !identity.IsProductService)
        {
            return;
        }

        if (options.EventsType is not null
            || (options.Events is { } events
                && (Overrides<MessageReceivedContext>(events, nameof(JwtBearerEvents.MessageReceived))
                    || Overrides<TokenValidatedContext>(events, nameof(JwtBearerEvents.TokenValidated))
                    || Overrides<AuthenticationFailedContext>(events, nameof(JwtBearerEvents.AuthenticationFailed)))))
        {
            throw new InvalidOperationException(EventsRefused);
        }

        options.Events ??= new JwtBearerEvents();
        var received = options.Events.OnMessageReceived;

        options.Events.OnMessageReceived = async message =>
        {
            await received(message);

            // Success() here ends authentication before the token is validated, so OnTokenValidated never runs: the
            // principal the callback set is checked now. Any other answer, or none, leaves the check to that callback.
            RefuseAcceptedNonPerson(message);
        };

        var failed = options.Events.OnAuthenticationFailed;

        options.Events.OnAuthenticationFailed = async failure =>
        {
            await failed(failure);

            // Success() here turns a token that failed validation into an authenticated principal, and OnTokenValidated
            // never ran for it: that principal is checked now.
            RefuseAcceptedNonPerson(failure);
        };

        var validated = options.Events.OnTokenValidated;

        options.Events.OnTokenValidated = async token =>
        {
            await validated(token);

            // Success() is what the bearer handler itself calls when no callback answers, so an earlier one waives
            // nothing here. Only an earlier refusal ends the check.
            if (token.Result is { Succeeded: false })
            {
                return;
            }

            if (!Accepts(token.HttpContext, token.Principal))
            {
                token.Fail(Failure);
            }
        };
    }

    /// <summary>
    /// Fails a callback's <c>Success()</c> whose principal a product service doesn't accept. Any other answer stands.
    /// </summary>
    private static void RefuseAcceptedNonPerson(ResultContext<JwtBearerOptions> context)
    {
        if (context.Result is { Succeeded: true } && !Accepts(context.HttpContext, context.Result.Principal))
        {
            context.Fail(Failure);
        }
    }

    /// <summary>
    /// Whether a product service accepts a principal: one naming a person, or a credential the operation declares it
    /// accepts.
    /// </summary>
    private static bool Accepts(HttpContext http, ClaimsPrincipal? principal)
    {
        if (principal is null)
        {
            return false;
        }

        if (TokenClients.PersonOf(principal) is not null)
        {
            return true;
        }

        if (OrganizationCredential.Of(principal) is not null && OrganizationCredential.DeclaredBy(http) is not null)
        {
            return true;
        }

        return TokenClients.KindOf(principal) == TokenClientKind.Send
            && SendCredential.SendId(principal) is not null
            && SendCredential.DeclaredBy(http);
    }

    /// <summary>
    /// Whether the scheme's events override the named event method, which alone calls the matching <c>On…</c>
    /// callback. A method that only hides it with <c>new</c> is not called by the scheme, so it doesn't count.
    /// </summary>
    private static bool Overrides<TContext>(JwtBearerEvents events, string method)
    {
        for (var type = events.GetType(); type is not null && type != typeof(JwtBearerEvents); type = type.BaseType)
        {
            var declared = type.GetMethod(
                method,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                [typeof(TContext)]);

            if (declared is not null && declared.GetBaseDefinition().DeclaringType == typeof(JwtBearerEvents))
            {
                return true;
            }
        }

        return false;
    }
}
