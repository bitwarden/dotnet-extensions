using Bitwarden.Server.Sdk.Features;
using Bitwarden.Server.Sdk.Resources.Caching;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Service.Features;

/// <summary>
/// The service cache's switches, read from feature flags (<see cref="ServiceCacheFlags"/>): the same flags for the
/// owner of a cache and every client reading it, so both follow one switch.
/// </summary>
/// <remarks>
/// <para>
/// Each flag is asked for with <see langword="false"/> as its default, so a flag nobody created, or LaunchDarkly being
/// unreachable, leaves caching and the write guard on. The write guard switched off switches caching off too, at the
/// same level: while a change may commit without invalidating, nobody reads the cache it couldn't invalidate.
/// </para>
/// <para>
/// Flags are evaluated for nobody in particular, in and out of a request
/// (<see cref="ServiceContextBuilder.ForNobodyInParticular"/>), so every party, the owner and every reader of its cache
/// get the same answer. A flag targeted at one party would otherwise let that party's writes skip invalidation while
/// other parties still read the entries those writes left stale. Targeting a party has no effect on these flags: set
/// them for everyone.
/// </para>
/// </remarks>
/// <param name="accessor">The request being handled, whose services evaluate its flags.</param>
/// <param name="scopes">Services for a check made outside a request.</param>
internal sealed class FeatureFlagServiceCacheSwitches(IHttpContextAccessor accessor, IServiceScopeFactory scopes)
    : IServiceCacheSwitches
{
    public bool Caches(string service, string resource) =>
        Evaluate(features =>
            !AnyOn(features, ServiceCacheFlags.OffFor(service, resource))
            && !AnyOn(features, ServiceCacheFlags.WriteGuardOffFor(service, resource)));

    public bool GuardsWrites(string service, string resource) =>
        Evaluate(features => !AnyOn(features, ServiceCacheFlags.WriteGuardOffFor(service, resource)));

    private static bool AnyOn(IFeatureService features, IReadOnlyList<string> flags) =>
        flags.Any(flag => features.IsEnabled(flag, defaultValue: false));

    private bool Evaluate(Func<IFeatureService, bool> check)
    {
        using var nobody = ServiceContextBuilder.ForNobodyInParticular();

        if (accessor.HttpContext?.RequestServices is { } requestServices)
        {
            return check(requestServices.GetRequiredService<IFeatureService>());
        }

        using var scope = scopes.CreateScope();
        return check(scope.ServiceProvider.GetRequiredService<IFeatureService>());
    }
}
