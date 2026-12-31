using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Builder;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// The verified context of a call from another service, kept in the request's features.
/// </summary>
/// <remarks>
/// <para>
/// At a domain service, the context-header middleware that
/// <see cref="CallerAuthorizationApplicationBuilderExtensions.UseCallerContext"/> adds discards anything set before it,
/// and sets this after verifying the call's context token. <see cref="IContext"/> and <see cref="ICallerProof"/> read
/// it, and only when the caller presented an internal service token.
/// </para>
/// <para>
/// A test that calls a handler without the pipeline sets it, as a test sets <c>HttpContext.User</c>, and it is believed
/// exactly as that middleware's result would be. Production code never sets it.
/// </para>
/// </remarks>
public interface IVerifiedContextFeature
{
    /// <summary>
    /// The call's verified context, or null when the call carries none.
    /// </summary>
    VerifiedContext? Context { get; set; }
}
