using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// Reads a domain service's context from the call's signed context token, once per request.
/// </summary>
/// <remarks>
/// <para>
/// After authentication, because only an internal service token's caller is believed
/// (<see cref="InternalCaller"/>); from anybody else the headers are ignored and the context is empty.
/// From a service, the context is what its context token says, and <see cref="CallerDelegation"/>
/// refuses a call whose token or headers can't be believed, before the operation runs.
/// </para>
/// <para>
/// An asserted context naming a person is refused <c>403</c> on its first hop unless the operation accepts
/// it from this caller (<see cref="AcceptsAssertedContextAttribute"/>). A later hop is not asked again: the
/// context was admitted where it was first asserted.
/// </para>
/// </remarks>
/// <param name="next">The rest of the pipeline.</param>
internal sealed class ContextHeaders(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext http)
    {
        // The feature is public so a test can set it on a request it builds by hand. In a host, only what this
        // middleware verified is believed, whatever an earlier step set.
        http.Features.Set<IVerifiedContextFeature>(null);

        if (InternalCaller.Is(CallerSession.Of(http)))
        {
            var verified = await CallerDelegation.VerifyAsync(http);

            if (verified.Refusal is { } refusal)
            {
                await RefuseAsync(http, refusal.Header, refusal.Detail, refusal.Status);
                return;
            }

            if (verified.Context is { } context)
            {
                if (AssertsAPersonUnaccepted(http, context))
                {
                    http.RequestServices.GetRequiredService<ILogger<ContextHeaders>>().LogWarning(
                        "Refused an asserted context naming a person: {Operation} accepts only a delegated one. Called by {Client}.",
                        http.GetEndpoint()?.DisplayName,
                        CallerSession.Of(http)?.FindFirst(InternalCaller.ClientClaim)?.Value);

                    await RefuseAsync(
                        http,
                        BitwardenHeaders.Delegation,
                        "This operation acts for a person only on their own request: the call's context must be delegated from "
                        + "their token, not asserted by the calling service.",
                        StatusCodes.Status403Forbidden);
                    return;
                }

                Keep(http, context);
            }
        }

        await next(http);
    }

    /// <summary>
    /// Whether a call's context is a service's assertion naming a person, at an operation that doesn't accept one from
    /// this caller (<see cref="AcceptsAssertedContextAttribute"/>).
    /// </summary>
    private static bool AssertsAPersonUnaccepted(HttpContext http, VerifiedContext context)
    {
        // A further hop of an asserted context was admitted where it was first asserted: a service holding only its own
        // credential can have nothing but a first hop signed, its own token as the subject.
        if (context.Mode != ContextToken.Asserted || context.User is null || context.Hops > 1)
        {
            return false;
        }

        var accepted = http.GetEndpoint()?.Metadata.GetMetadata<AcceptsAssertedContextAttribute>();
        return accepted is null || !accepted.Admits(CallerSession.Of(http)?.FindFirst(InternalCaller.ClientClaim)?.Value);
    }

    /// <summary>
    /// Keeps a call's verified context for the rest of the request, in place of anything set before.
    /// </summary>
    internal static void Keep(HttpContext http, VerifiedContext verified) =>
        http.Features.Set<IVerifiedContextFeature>(new VerifiedContextFeature { Context = verified });

    /// <summary>
    /// The verified context of a call from another service, or null when there is none.
    /// </summary>
    internal static VerifiedContext? Verified(HttpContext http) =>
        http.Features.Get<IVerifiedContextFeature>()?.Context;

    /// <summary>
    /// Answers <c>400</c> (or the status given) in the standard error shape, pointing at the header.
    /// </summary>
    internal static Task RefuseAsync(HttpContext http, string header, string detail, int status = StatusCodes.Status400BadRequest) =>
        ErrorDocument.WriteAsync(http, status, detail, header);
}
