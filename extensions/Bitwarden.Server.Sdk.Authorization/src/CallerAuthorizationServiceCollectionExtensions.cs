using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Authorization.CallChains;
using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Registers context authorization: who a request concerns, what an operation demands of its caller, and the
/// checks that refuse a caller who doesn't meet it.
/// </summary>
public static class CallerAuthorizationServiceCollectionExtensions
{
    /// <summary>
    /// Adds context authorization, with a fallback policy that closes every operation that doesn't say
    /// otherwise.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Call it after the Bearer scheme is added (<c>AddBitwardenAuthentication</c>). Every registration but the
    /// handlers and the fallback policy is tried, so a service can replace one by registering its own first. Each
    /// handler is added once, however often this is called.
    /// </para>
    /// <para>
    /// Whether the service is a product service, which people call with their own session, or a domain service, which
    /// other services call, is read from the <see cref="IServiceIdentity"/> the service registers, the one place it is
    /// said. Everything this registers reads it from there when first resolved.
    /// </para>
    /// <para>
    /// The middleware it needs is added with <see cref="Microsoft.AspNetCore.Builder.CallerAuthorizationApplicationBuilderExtensions"/>.
    /// </para>
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddCallerAuthorization(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        // Singleton, not scoped. It holds nothing: it reads IHttpContextAccessor, which flows
        // on the execution context, so one instance answers correctly for every request. That
        // matters beyond allocation: a scoped instance captured by something longer-lived, such
        // as an Entity Framework model, would answer for whichever request built it.
        services.TryAddSingleton<IContext>(provider => new CurrentContext(
            provider.GetRequiredService<IHttpContextAccessor>(),
            provider.GetRequiredService<IServiceIdentity>().IsProductService));
        // Singleton for the same reason: it holds nothing.
        services.TryAddSingleton<ICallerProof>(provider => new CallerProof(
            provider.GetRequiredService<IHttpContextAccessor>(),
            provider.GetRequiredService<IServiceIdentity>().IsProductService));

        services.TryAddSingleton<TrustedProxies>();

        // A token is accepted only where it is addressed: at a product service, a person's
        // token exchanged for that product; at a domain service, a service's token issued for it.
        // Always on, so no service can forget it.
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IPostConfigureOptions<JwtBearerOptions>, ServiceAudience>());

        // Identity, scopes and context are believed only from an identity of a trusted type (CallerSession): the
        // Bearer scheme's, typed here, and any the service names in CallerAuthorizationOptions.
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IPostConfigureOptions<JwtBearerOptions>, BearerSessionIdentity>());
        services.AddOptions<CallerAuthorizationOptions>();

        // Where a person's session ends, the session must name the person. A token that does not
        // is refused at authentication, before anything could treat it as acting for nobody. It
        // checks nothing at a domain service.
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IPostConfigureOptions<JwtBearerOptions>, PersonSessionTokens>());
        // Built once the host has started, so a Bearer scheme the check can't hook stops the service then, not at its
        // first request.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, PersonSessionTokensCheck>());

        // A named owner is carried on outgoing calls, never into this service's own context. Holds nothing, as IContext.
        services.TryAddSingleton<IRequestNamedOwner, RequestNamedOwner>();

        // It reads the session and the standing resolved for the request (UseCallerContext) off
        // IHttpContextAccessor, and holds nothing. Registered for every service even though only a
        // product service has a user session: below the product layer it answers None, which is
        // correct, and no domain service asks. A product service registers the ICurrentStanding it
        // reads the standing from; this doesn't, as only the standing's owner can answer it.
        services.TryAddSingleton<ICallerRole, CallerRole>();
        // Scoped, not singleton: it reads the context of the request being authorized.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, ContextRequirementsHandler>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, AnyScopeHandler>());
        services.TryAddScoped<IOrganizationCreation, OrganizationCreation>();
        // AddAuthorization registers the framework's result handler, which refuses with a bare status. That one is
        // replaced, whichever was called first; a handler the service registered itself is kept. The last registration
        // is the one resolved, and it is the framework's only when nothing else is registered.
        var resultHandler = services.LastOrDefault(d => d.ServiceType == typeof(IAuthorizationMiddlewareResultHandler));
        if (resultHandler is null || resultHandler.ImplementationType == typeof(AuthorizationMiddlewareResultHandler))
        {
            services.Replace(ServiceDescriptor.Singleton<IAuthorizationMiddlewareResultHandler, AuthorizationResultHandler>());
        }

        // Every operation is authenticated unless it says otherwise. The fallback policy is what
        // makes that true by default rather than by each author remembering, so a new endpoint is
        // closed until someone opens it.
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder()
                .AddRequirements(new ContextRequirements(new AuthorizationAttribute()))
                .Build());

        services.AddOptions<CallChainOptions>().BindConfiguration(CallChainOptions.SectionName);
        services.TryAddSingleton<CallChainMetrics>();

        return services;
    }
}
