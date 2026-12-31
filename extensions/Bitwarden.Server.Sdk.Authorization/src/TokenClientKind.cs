namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// The kind of client a validated token was issued to, as <see cref="TokenClients.KindOf"/> reads it.
/// </summary>
internal enum TokenClientKind
{
    /// <summary>
    /// None this package recognises: no person, organization, machine or Send.
    /// </summary>
    None = 0,

    /// <summary>
    /// A person's session.
    /// </summary>
    Person,

    /// <summary>
    /// An organization's API key.
    /// </summary>
    Organization,

    /// <summary>
    /// A Secrets Manager machine account.
    /// </summary>
    ServiceAccount,

    /// <summary>
    /// A PAM access connector.
    /// </summary>
    AccessConnector,

    /// <summary>
    /// A token minted for one Send's link.
    /// </summary>
    Send,
}
