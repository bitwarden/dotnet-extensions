using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// Recognises an organization credential on a request whose operation accepts one.
/// </summary>
internal static class OrganizationCredential
{
    /// <summary>
    /// The organization a token is a credential for, with nobody behind it: an organization's API key
    /// (<see cref="TokenClients.OrganizationOf"/>), or a machine account's or access connector's token
    /// (<see cref="TokenClients.MachineOrganizationOf"/>).
    /// </summary>
    internal static Guid? Of(ClaimsPrincipal principal) =>
        TokenClients.OrganizationOf(principal) ?? TokenClients.MachineOrganizationOf(principal);

    /// <summary>
    /// The organization whose own API key a token is, or null for any other token, a machine's included.
    /// </summary>
    /// <remarks>
    /// Only the organization's own key acts as its owner. A machine account or access connector reaches only what it
    /// is granted, which the service that holds the grant decides.
    /// </remarks>
    internal static Guid? KeyOf(ClaimsPrincipal principal) => TokenClients.OrganizationOf(principal);

    /// <summary>
    /// What the operation being called declares, or null when it accepts no organization credential.
    /// </summary>
    internal static AcceptsOrganizationCredentialAttribute? DeclaredBy(HttpContext http) =>
        http.GetEndpoint()?.Metadata.GetMetadata<AcceptsOrganizationCredentialAttribute>();

    /// <summary>
    /// The organization of an authenticated organization credential calling an operation that
    /// accepts one; null for anything else, a person's session included.
    /// </summary>
    internal static Guid? Accepted(HttpContext http) =>
        CallerSession.Of(http) is { } session && DeclaredBy(http) is not null
            ? Of(session)
            : null;

    /// <summary>
    /// The organization of an authenticated organization's own API key calling an operation that accepts an
    /// organization credential; null for anything else, a machine's token included.
    /// </summary>
    internal static Guid? AcceptedKey(HttpContext http) =>
        CallerSession.Of(http) is { } session && DeclaredBy(http) is not null
            ? KeyOf(session)
            : null;
}
