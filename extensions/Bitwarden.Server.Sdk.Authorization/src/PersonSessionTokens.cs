using System.Reflection;
using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Authentication.JwtBearer;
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
/// replacing it. A refusal that callback gave stands. A token it accepted is still checked here. The scheme calls
/// that callback only through <see cref="JwtBearerEvents.TokenValidated"/>, and never when its events come from
/// <see cref="Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions.EventsType"/> or from a subclass that
/// overrides <see cref="JwtBearerEvents.TokenValidated"/>. The check could never run there, so such a product service
/// is stopped as the host starts (<see cref="PersonSessionTokensCheck"/>).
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
        "A product service's Bearer scheme refuses a token that names no person in JwtBearerOptions.Events.OnTokenValidated. "
        + "The scheme skips that check when JwtBearerOptions.EventsType is set, or when Events is a subclass that "
        + "overrides TokenValidated. Leave EventsType unset, don't override TokenValidated, and put your own token "
        + "handling in Events.OnTokenValidated: the check runs after it.";

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">
    /// A product service's Bearer scheme sets <c>EventsType</c>, or its <c>Events</c> overrides <c>TokenValidated</c>.
    /// </exception>
    public void PostConfigure(string? name, JwtBearerOptions options)
    {
        if (name != JwtBearerDefaults.AuthenticationScheme || !identity.IsProductService)
        {
            return;
        }

        if (options.EventsType is not null || (options.Events is { } events && OverridesTokenValidated(events)))
        {
            throw new InvalidOperationException(EventsRefused);
        }

        options.Events ??= new JwtBearerEvents();
        var previous = options.Events.OnTokenValidated;

        options.Events.OnTokenValidated = async validated =>
        {
            await previous(validated);

            // Success() is what the bearer handler itself calls when no callback answers, so an earlier one waives
            // nothing here. Only an earlier refusal ends the check.
            if (validated.Result is { Succeeded: false })
            {
                return;
            }

            if (validated.Principal is not { } principal)
            {
                validated.Fail(Failure);
                return;
            }

            if (TokenClients.PersonOf(principal) is not null)
            {
                return;
            }

            if (OrganizationCredential.Of(principal) is not null
                && OrganizationCredential.DeclaredBy(validated.HttpContext) is not null)
            {
                return;
            }

            if (TokenClients.KindOf(principal) == TokenClientKind.Send
                && SendCredential.SendId(principal) is not null
                && SendCredential.DeclaredBy(validated.HttpContext))
            {
                return;
            }

            validated.Fail(Failure);
        };
    }

    /// <summary>
    /// Whether the scheme's events override <see cref="JwtBearerEvents.TokenValidated"/>, which alone calls
    /// <see cref="JwtBearerEvents.OnTokenValidated"/>. A method that only hides it with <c>new</c> is not called by the
    /// scheme, so it doesn't count.
    /// </summary>
    private static bool OverridesTokenValidated(JwtBearerEvents events)
    {
        for (var type = events.GetType(); type is not null && type != typeof(JwtBearerEvents); type = type.BaseType)
        {
            var method = type.GetMethod(
                nameof(JwtBearerEvents.TokenValidated),
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                [typeof(TokenValidatedContext)]);

            if (method is not null && method.GetBaseDefinition().DeclaringType == typeof(JwtBearerEvents))
            {
                return true;
            }
        }

        return false;
    }
}
