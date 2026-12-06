using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// Renders an authentication or authorization failure as the standard error document.
/// </summary>
/// <remarks>
/// Without this the framework writes a bare <c>401</c> or <c>403</c> with no body, which
/// contradicts the <c>default</c> response every operation advertises: a generated client would
/// have nothing to deserialise on the two failures it is most likely to meet.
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

        if (authorizeResult.Challenged)
        {
            await ErrorDocument.WriteAsync(context, StatusCodes.Status401Unauthorized, ErrorDetails.Unauthenticated);
        }
        else
        {
            await ErrorDocument.WriteAsync(
                context, StatusCodes.Status403Forbidden, Reason(authorizeResult) ?? ErrorDetails.Forbidden);
        }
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
