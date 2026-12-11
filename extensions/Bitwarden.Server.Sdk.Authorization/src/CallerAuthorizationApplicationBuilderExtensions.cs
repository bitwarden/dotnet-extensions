using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Authorization.CallChains;
using Bitwarden.Server.Sdk.Context;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Builder;

/// <summary>
/// Adds context authorization's middleware to the pipeline, each at the point a service's pipeline needs it.
/// </summary>
public static class CallerAuthorizationApplicationBuilderExtensions
{
    /// <summary>
    /// Takes the address and scheme a request was forwarded from only from a trusted proxy (<c>ForwardedHeaders:*</c>),
    /// and never from what a client wrote.
    /// </summary>
    /// <remarks>
    /// Add it before anything reads the connection's address or scheme.
    /// </remarks>
    /// <param name="app">The pipeline.</param>
    /// <returns>The pipeline.</returns>
    public static IApplicationBuilder UseForwardedClientAddress(this IApplicationBuilder app) =>
        app.UseMiddleware<ForwardedClientAddress>();

    /// <summary>
    /// Adds what the service's kind needs to believe whom a request concerns, as its <see cref="IServiceIdentity"/>
    /// says, the one place it is said: at a product service, the refusal of every header only services send and the
    /// person's current standing (<see cref="UseContextRefusal"/>, then <see cref="UseCurrentStanding"/>); at a domain
    /// service, the call's verified context token (<see cref="UseContextHeaders"/>).
    /// </summary>
    /// <remarks>
    /// Add it after authentication and before authorization. A product service must register an
    /// <see cref="ICurrentStanding"/>; without one the pipeline fails to build, so the service fails at startup.
    /// </remarks>
    /// <param name="app">The pipeline.</param>
    /// <returns>The pipeline.</returns>
    public static IApplicationBuilder UseCallerContext(this IApplicationBuilder app) =>
        app.ApplicationServices.GetRequiredService<IServiceIdentity>().IsProductService
            ? app.UseContextRefusal().UseCurrentStanding()
            : app.UseContextHeaders();

    /// <summary>
    /// Refuses a request to a product service that carries any header only another service sends
    /// (<see cref="Bitwarden.Server.Sdk.Context.BitwardenHeaders.ServiceOnly"/>).
    /// </summary>
    /// <remarks>
    /// Added by <see cref="UseCallerContext"/> at a product service. Add it before authorization and anything that reads
    /// the context, so the answer is the same whatever the token.
    /// </remarks>
    /// <param name="app">The pipeline.</param>
    /// <returns>The pipeline.</returns>
    public static IApplicationBuilder UseContextRefusal(this IApplicationBuilder app) =>
        app.UseMiddleware<ContextRefusal>();

    /// <summary>
    /// At a domain service, believes another service's call only as its signed context token says: a missing or forged
    /// token is refused <c>401</c>, and a malformed or disagreeing context <c>400</c>.
    /// </summary>
    /// <remarks>
    /// Added by <see cref="UseCallerContext"/> at a domain service. Add it after authentication and before
    /// authorization.
    /// </remarks>
    /// <param name="app">The pipeline.</param>
    /// <returns>The pipeline.</returns>
    public static IApplicationBuilder UseContextHeaders(this IApplicationBuilder app) =>
        app.UseMiddleware<ContextHeaders>();

    /// <summary>
    /// At a product service, reads the person's current standing in the organization or provider their session names,
    /// once per request, and refuses a request from somebody who no longer holds it (<see cref="ICurrentStanding"/>):
    /// <c>404</c> when they are no longer a member, <c>403</c> when a client organization's session is no longer the
    /// provider's staff. <see cref="ICallerRole"/> answers from what it read.
    /// </summary>
    /// <remarks>
    /// Added by <see cref="UseCallerContext"/> at a product service. Add it after authentication and before
    /// authorization. The service must register an <see cref="ICurrentStanding"/>; without one the pipeline fails to
    /// build, so the service fails at startup.
    /// </remarks>
    /// <param name="app">The pipeline.</param>
    /// <returns>The pipeline.</returns>
    public static IApplicationBuilder UseCurrentStanding(this IApplicationBuilder app) =>
        app.UseMiddleware<CurrentStandingCheck>();

    /// <summary>
    /// Keeps the chain of services a call passed through, believed from another service only, and notices a call back
    /// into this service while one of its own requests waits.
    /// </summary>
    /// <remarks>
    /// Add it after authorization, so an operation naming its own scheme has authenticated its caller.
    /// </remarks>
    /// <param name="app">The pipeline.</param>
    /// <returns>The pipeline.</returns>
    public static IApplicationBuilder UseCallChainCheck(this IApplicationBuilder app) =>
        app.UseMiddleware<CallChainCheck>();
}
