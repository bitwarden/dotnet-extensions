using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// Renders an authentication or authorization failure as the standard error document.
/// </summary>
/// <remarks>
/// <para>
/// Without this the framework writes a bare <c>401</c> or <c>403</c> with no body, which
/// contradicts the <c>default</c> response every operation advertises: a generated client would
/// have nothing to deserialise on the two failures it is most likely to meet.
/// </para>
/// <para>
/// The framework's handler still runs first, so the scheme challenges or forbids as it would alone: a
/// <c>401</c> carries its <c>WWW-Authenticate</c>, and a service's <c>OnChallenge</c> and <c>OnForbidden</c>
/// run. The document is then written as the body of the bare <c>401</c> or <c>403</c> that leaves. A scheme
/// or a service that answers with another status, or with a body of its own, keeps its answer. A host with no
/// scheme to challenge or forbid with gets the document alone.
/// </para>
/// </remarks>
internal sealed class AuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Succeeded)
        {
            await _default.HandleAsync(next, context, policy, authorizeResult);
            return;
        }

        var status = authorizeResult.Challenged ? StatusCodes.Status401Unauthorized : StatusCodes.Status403Forbidden;

        if (await HasSchemeAsync(context, policy, authorizeResult.Challenged))
        {
            await _default.HandleAsync(next, context, policy, authorizeResult);

            if (context.Response.HasStarted || context.Response.StatusCode != status)
            {
                return;
            }
        }

        await ErrorDocument.WriteAsync(
            context,
            status,
            authorizeResult.Challenged ? ErrorDetails.Unauthenticated : Reason(authorizeResult) ?? ErrorDetails.Forbidden);
    }

    /// <summary>
    /// Whether there is a scheme to challenge or forbid with: one the policy names, or the host's default.
    /// </summary>
    private static async Task<bool> HasSchemeAsync(HttpContext context, AuthorizationPolicy policy, bool challenged)
    {
        if (policy.AuthenticationSchemes.Count > 0)
        {
            return true;
        }

        if (context.RequestServices?.GetService<IAuthenticationSchemeProvider>() is not { } schemes)
        {
            return false;
        }

        return (challenged ? await schemes.GetDefaultChallengeSchemeAsync() : await schemes.GetDefaultForbidSchemeAsync())
            is not null;
    }

    /// <summary>
    /// The first reason this package's own handlers gave, when they gave one.
    /// </summary>
    /// <remarks>
    /// Safe to return: these say which scope, header or role the operation needs, which a caller must
    /// know to succeed, and none of them disclose anything about the resource. A reason another handler
    /// gave is never returned, as nothing here knows what it says: the caller is told only that the request
    /// is forbidden.
    /// </remarks>
    private static string? Reason(PolicyAuthorizationResult result) =>
        result.AuthorizationFailure?.FailureReasons
            .FirstOrDefault(reason => reason.Handler is ContextRequirementsHandler or AnyScopeHandler)?.Message;
}
