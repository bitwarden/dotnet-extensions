using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// Admits a caller holding any one of the operation's scopes.
/// </summary>
/// <param name="caller">What the request names, for a forbidden provider.</param>
/// <param name="identity">Whether this is a product service, where the provider is the session's and not a header's.</param>
internal sealed class AnyScopeHandler(IContext caller, IServiceIdentity identity) : AuthorizationHandler<AnyScopeRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        AnyScopeRequirement requirement)
    {
        var session = CallerSession.Of(context.User, (context.Resource as HttpContext)?.RequestServices);

        if (session is null)
        {
            // Left unsucceeded, as the platform's own handler leaves it, so an unauthenticated caller
            // is challenged with a 401 rather than forbidden.
            return Task.CompletedTask;
        }

        if (requirement.ForbidsProvider && caller.ProviderId is not null)
        {
            context.Fail(new AuthorizationFailureReason(
                this,
                ContextRequirementsHandler.Describe(
                    identity.IsProductService, ContextRequirement.Forbidden, BitwardenHeaders.Provider, "a provider")));
        }
        else if (requirement.Scopes.Any(scope => CallerScopes.Holds(session, scope)))
        {
            context.Succeed(requirement);
        }
        else
        {
            context.Fail(new AuthorizationFailureReason(
                this,
                $"One of the {string.Join(", ", requirement.Scopes.Select(scope => $"'{scope}'"))} scopes is required."));
        }

        return Task.CompletedTask;
    }
}
