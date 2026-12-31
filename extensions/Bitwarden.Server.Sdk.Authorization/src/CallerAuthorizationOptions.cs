namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// Which identities on a request this package believes.
/// </summary>
/// <remarks>
/// Every identity, scope and context this package reads comes from an identity of a trusted authentication type. The
/// Bearer scheme's is always trusted: <c>AddCallerAuthorization</c> types its identity <c>Bearer</c>. An identity of
/// any other type is ignored, so another scheme added to a host, or a principal its own code puts on the request,
/// proves nothing here until the service names its type.
/// </remarks>
public sealed class CallerAuthorizationOptions
{
    /// <summary>
    /// Authentication types besides <c>Bearer</c> whose identities this service believes, compared ordinally.
    /// </summary>
    /// <remarks>
    /// Add one only for an identity the service itself establishes and vouches for, such as a principal its own
    /// endpoint puts on the request after checking a key: <c>services.Configure&lt;CallerAuthorizationOptions&gt;(o =>
    /// o.TrustedAuthenticationTypes.Add("ApiKey"))</c>.
    /// </remarks>
    public ISet<string> TrustedAuthenticationTypes { get; } = new HashSet<string>(StringComparer.Ordinal);
}
