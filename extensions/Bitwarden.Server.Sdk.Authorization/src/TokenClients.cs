using System.Security.Claims;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// Reads which kind of client a validated token was issued to.
/// </summary>
/// <remarks>
/// <para>
/// Decided as the server's own <c>CurrentContext</c> decides it: first the token's <c>type</c> claim, then an
/// organization API key's <c>organization.</c> client prefix, and only then the <c>sub</c>. A token is never taken
/// for a person's because of the shape of its other claims.
/// </para>
/// <para>
/// A person's token carries no <c>type</c>, or <c>User</c>, and a <c>sub</c> that is an identifier. An organization's
/// API key carries a <c>client_id</c> of <c>organization.{id}</c>, the same organization in its <c>client_sub</c>, and
/// no <c>sub</c>: its issuer writes the client's own <c>sub</c> and <c>type</c> claims as <c>client_sub</c> and
/// <c>client_type</c>. Every identifier must be one: an all-zero identifier names nobody.
/// </para>
/// </remarks>
internal static class TokenClients
{
    /// <summary>
    /// <see cref="FlagSubject.TypeClaim"/>'s value on a person's token, where the token carries one.
    /// </summary>
    internal const string UserType = "User";

    /// <summary>
    /// The claim an organization's API key names its organization in: the client's own <c>sub</c>, which the issuer
    /// prefixes with <c>client_</c>.
    /// </summary>
    internal const string ClientSubjectClaim = "client_sub";

    /// <summary>
    /// The kind of client a validated token was issued to.
    /// </summary>
    /// <param name="token">The token's claims.</param>
    internal static TokenClientKind KindOf(ClaimsPrincipal token)
    {
        switch (token.FindFirst(FlagSubject.TypeClaim)?.Value)
        {
            case FlagSubject.SendType:
                return TokenClientKind.Send;
            case FlagSubject.ServiceAccountType:
                return TokenClientKind.ServiceAccount;
            case FlagSubject.AccessConnectorType:
                return TokenClientKind.AccessConnector;
            case null or UserType or FlagSubject.OrganizationType:
                break;
            default:
                return TokenClientKind.None;
        }

        if (OrganizationOf(token) is not null)
        {
            return TokenClientKind.Organization;
        }

        return token.FindFirst(FlagSubject.TypeClaim)?.Value != FlagSubject.OrganizationType
            && Identifier(token.FindFirst(CurrentContext.SubjectClaim)?.Value) is not null
                ? TokenClientKind.Person
                : TokenClientKind.None;
    }

    /// <summary>
    /// The person a validated token was issued to, or null when it is not a person's.
    /// </summary>
    /// <param name="token">The token's claims.</param>
    internal static Guid? PersonOf(ClaimsPrincipal token) =>
        KindOf(token) == TokenClientKind.Person
            ? Identifier(token.FindFirst(CurrentContext.SubjectClaim)?.Value)
            : null;

    /// <summary>
    /// The organization an organization's API key was issued for, or null for any other token: its
    /// <c>client_id</c> is <c>organization.{id}</c>, its <c>client_sub</c> names the same organization, and it has no
    /// <c>sub</c>.
    /// </summary>
    /// <param name="token">The token's claims.</param>
    internal static Guid? OrganizationOf(ClaimsPrincipal token)
    {
        if (token.FindFirst(CurrentContext.SubjectClaim) is not null
            || token.FindFirst(InternalCaller.ClientClaim)?.Value is not { } clientId
            || !clientId.StartsWith(FlagSubject.OrganizationClientPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var named = Identifier(token.FindFirst(ClientSubjectClaim)?.Value);

        return named is { } organization
            && Identifier(clientId[FlagSubject.OrganizationClientPrefix.Length..]) == organization
                ? organization
                : null;
    }

    /// <summary>
    /// The organization a validated token was issued for: an organization's API key's own organization, otherwise its
    /// <c>organization</c> claim (a person's session for an organization, a machine account's or an access connector's
    /// token); null when it names none.
    /// </summary>
    /// <param name="token">The token's claims.</param>
    internal static Guid? IssuedFor(ClaimsPrincipal token) =>
        OrganizationOf(token) ?? Identifier(token.FindFirst(CallerRole.OrganizationClaim)?.Value);

    /// <summary>
    /// The organization a machine account's or access connector's token acts in, or null for any other token: its
    /// <c>type</c> says it is one, and its <c>organization</c> claim names the organization.
    /// </summary>
    /// <param name="token">The token's claims.</param>
    internal static Guid? MachineOrganizationOf(ClaimsPrincipal token) =>
        KindOf(token) is TokenClientKind.ServiceAccount or TokenClientKind.AccessConnector
            ? Identifier(token.FindFirst(CallerRole.OrganizationClaim)?.Value)
            : null;

    /// <summary>
    /// A claim's value as an identifier, or null when it is not one or is all zeros.
    /// </summary>
    /// <param name="value">The claim's value.</param>
    internal static Guid? Identifier(string? value) =>
        Guid.TryParse(value, out var identifier) ? Identifier(identifier) : null;

    /// <summary>
    /// An identifier, or null when it is all zeros.
    /// </summary>
    /// <param name="value">The identifier.</param>
    internal static Guid? Identifier(Guid value) => value != Guid.Empty ? value : null;
}
