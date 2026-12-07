using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// Decides whether a caller satisfies an operation's <see cref="AuthorizationAttribute"/>.
/// </summary>
/// <param name="context">What the current request carries about its caller.</param>
/// <param name="caller">What the caller's current standing says they may do.</param>
/// <param name="identity">Whether this is a product service, where a person's session ends.</param>
internal sealed class ContextRequirementsHandler(IContext context, ICallerRole caller, IServiceIdentity identity)
    : AuthorizationHandler<ContextRequirements>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext authorization,
        ContextRequirements requirement)
    {
        var options = requirement.Options;

        if (options.Anonymous)
        {
            authorization.Succeed(requirement);
            return Task.CompletedTask;
        }

        var http = authorization.Resource as HttpContext;
        var session = CallerSession.Of(authorization.User, http?.RequestServices);

        if (session is null)
        {
            // Left unsucceeded rather than explicitly failed, so the framework challenges with a
            // 401 instead of forbidding with a 403: the caller may simply not have presented a
            // token yet.
            return Task.CompletedTask;
        }

        var credential = identity.IsProductService && http is not null
            && OrganizationCredential.Accepted(http) is not null
                ? OrganizationCredential.DeclaredBy(http)
                : null;

        var required = credential?.Scope ?? options.Scope;

        // Read from the token rather than from IContext. A scope is what the token itself grants; what a call is
        // about comes from the session or the verified context token. The two are kept apart.
        if (required is { Length: > 0 } scope && !CallerScopes.Holds(session, scope))
        {
            authorization.Fail(new AuthorizationFailureReason(this, $"The '{scope}' scope is required."));
            return Task.CompletedTask;
        }

        if (StandingIsUnresolved(identity.IsProductService, http))
        {
            authorization.Fail(new AuthorizationFailureReason(this, StandingUnresolved));
            return Task.CompletedTask;
        }

        if (!Satisfies(options.Organization, context.OrganizationId is not null))
        {
            authorization.Fail(new AuthorizationFailureReason(
                this, Describe(identity.IsProductService, options.Organization, BitwardenHeaders.Organization, "an organization")));
            return Task.CompletedTask;
        }

        // Not asked of an organization credential: no person is acting, and the operation's
        // declaration is that it accepts a request with nobody behind it.
        if (credential is null && !Satisfies(options.User, context.UserId is not null))
        {
            authorization.Fail(new AuthorizationFailureReason(
                this, Describe(identity.IsProductService, options.User, BitwardenHeaders.User, "a person")));
            return Task.CompletedTask;
        }

        if (!Satisfies(options.Provider, context.ProviderId is not null))
        {
            authorization.Fail(new AuthorizationFailureReason(
                this, Describe(identity.IsProductService, options.Provider, BitwardenHeaders.Provider, "a provider")));
            return Task.CompletedTask;
        }

        // Below the product layer both of these are left at their defaults and neither runs, so
        // a domain service pays nothing for them and cannot accidentally depend on a session it
        // will never see.
        if (options.OrganizationRole != OrganizationRole.None && caller.Role < options.OrganizationRole)
        {
            authorization.Fail(new AuthorizationFailureReason(
                this, $"The caller must have at least the {options.OrganizationRole} role in the organization."));
            return Task.CompletedTask;
        }

        if (options.ProviderRole != ProviderRole.None && caller.ProviderRole < options.ProviderRole)
        {
            authorization.Fail(new AuthorizationFailureReason(
                this, $"The caller must have at least the {options.ProviderRole} role in the provider."));
            return Task.CompletedTask;
        }

        if (!caller.Holds(options.Permission))
        {
            authorization.Fail(new AuthorizationFailureReason(
                this, $"The caller must hold the {options.Permission} permission."));
            return Task.CompletedTask;
        }

        authorization.Succeed(requirement);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Why a person's request was refused when their current standing wasn't resolved.
    /// </summary>
    internal const string StandingUnresolved = "The caller's current standing in what their session names wasn't resolved.";

    /// <summary>
    /// Whether a person's session names an organization or provider whose current standing should have been resolved
    /// and wasn't.
    /// </summary>
    /// <remarks>
    /// Such a session is answered from what the person holds there now, never from the session alone. Where the
    /// standing check should have resolved it, on an operation that isn't open to anybody, and nothing did (a host
    /// without the check, an operation authenticated by a scheme the check didn't see, or a pipeline that resolves it
    /// too late), every requirement refuses the request rather than trust it. A request that reached no operation has
    /// nothing to authorize: routing answers it.
    /// </remarks>
    /// <param name="isProductService">Whether this is a product service, the only kind holding people's sessions.</param>
    /// <param name="http">The request.</param>
    internal static bool StandingIsUnresolved(bool isProductService, HttpContext? http) =>
        isProductService
        && http?.GetEndpoint() is { } endpoint
        && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
        && CurrentContext.Subject(http) is not null
        && (CallerRole.IssuedFor(http) is not null || CallerRole.ProviderIssuedFor(http) is not null)
        && CallerStanding.Of(http) is null;

    private static bool Satisfies(ContextRequirement requirement, bool present) => requirement switch
    {
        ContextRequirement.Required => present,
        ContextRequirement.Forbidden => !present,
        _ => true,
    };

    /// <summary>
    /// Why a requirement refused the request: in a product service, what the session names (the
    /// only place its context comes from); below it, the header the calling service
    /// sent or didn't.
    /// </summary>
    internal static string Describe(bool isProductService, ContextRequirement requirement, string header, string what) =>
        isProductService
            ? requirement == ContextRequirement.Required
                ? $"The session must name {what}."
                : $"This operation does not accept a session that names {what}."
            : requirement == ContextRequirement.Required
                ? $"The '{header}' header is required."
                : $"The '{header}' header is not accepted by this operation.";
}
