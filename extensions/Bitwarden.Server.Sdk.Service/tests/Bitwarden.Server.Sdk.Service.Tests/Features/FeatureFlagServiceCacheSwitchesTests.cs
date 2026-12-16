using Bitwarden.Server.Sdk.Resources.Caching;
using Bitwarden.Server.Sdk.Service.Features;
using Bitwarden.Server.Sdk.Service.Tests.TestHost;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bitwarden.Server.Sdk.Service.Tests.Features;

/// <summary>
/// Every service's cache switches are feature flags, at three levels, for caching and for the write guard.
/// </summary>
/// <remarks>
/// Flags come from <c>Features:FlagValues</c>, served offline, so nothing leaves the process.
/// </remarks>
public sealed class FeatureFlagServiceCacheSwitchesTests
{
    private const string Shelf = "shelf-service";

    [Fact]
    public async Task NoFlagSet_CachesAndGuards()
    {
        var switches = await SwitchesAsync([]);

        Assert.True(switches.Caches(Shelf, "book"));
        Assert.True(switches.GuardsWrites(Shelf, "book"));
    }

    [Theory]
    [InlineData("disable-service-cache", false, false)]
    [InlineData("disable-service-cache.shelf-service", false, false)]
    [InlineData("disable-service-cache.shelf-service.book", false, true)]
    [InlineData("disable-service-cache.shelf-service.loan", true, false)]
    [InlineData("disable-service-cache.lending-service", true, true)]
    public async Task CachingOff_AtEachLevel(string flag, bool booksCached, bool loansCached)
    {
        var switches = await SwitchesAsync(new() { [flag] = "true" });

        Assert.Equal(booksCached, switches.Caches(Shelf, "book"));
        Assert.Equal(loansCached, switches.Caches(Shelf, "loan"));
        Assert.True(switches.GuardsWrites(Shelf, "book"));
    }

    // The guard off lets a change commit without invalidating, so nobody reads that cache either.
    [Theory]
    [InlineData("disable-service-cache-write-guard", false)]
    [InlineData("disable-service-cache-write-guard.shelf-service", true)]
    [InlineData("disable-service-cache-write-guard.shelf-service.book", true)]
    public async Task WriteGuardOff_AtEachLevel_AlsoStopsCaching(string flag, bool otherServicesGuarded)
    {
        var switches = await SwitchesAsync(new() { [flag] = "true" });

        Assert.False(switches.GuardsWrites(Shelf, "book"));
        Assert.False(switches.Caches(Shelf, "book"));
        Assert.Equal(otherServicesGuarded, switches.GuardsWrites("lending-service", "book"));
        Assert.Equal(otherServicesGuarded, switches.Caches("lending-service", "book"));
    }

    [Fact]
    public async Task WriteGuardOffForOneResource_OthersGuarded()
    {
        var switches = await SwitchesAsync(new() { ["disable-service-cache-write-guard.shelf-service.book"] = "true" });

        Assert.True(switches.GuardsWrites(Shelf, "loan"));
        Assert.True(switches.Caches(Shelf, "loan"));
    }

    [Fact]
    public async Task FlagsSetFalse_CachesAndGuards()
    {
        var switches = await SwitchesAsync(new()
        {
            ["disable-service-cache"] = "false",
            ["disable-service-cache-write-guard"] = "false",
        });

        Assert.True(switches.Caches(Shelf, "book"));
        Assert.True(switches.GuardsWrites(Shelf, "book"));
    }

    // The caching packages' always-on default, registered after the service's own, doesn't replace the flags.
    [Fact]
    public async Task CachingPackagesDefault_RegisteredLater_FlagsStillApply()
    {
        await using var service = await SessionHost.StartAsync(
            productService: false,
            Flags(new() { ["disable-service-cache"] = "true" }),
            services => services.TryAddSingleton(ServiceCacheSwitches.AlwaysOn));

        var switches = service.Resolve<IServiceCacheSwitches>();

        Assert.IsType<FeatureFlagServiceCacheSwitches>(switches);
        Assert.False(switches.Caches(Shelf, "book"));
    }

    private static async Task<IServiceCacheSwitches> SwitchesAsync(Dictionary<string, string> flags)
    {
        // Evaluated outside a request, for nobody in particular: offline flag values answer every context alike.
        await using var service = await SessionHost.StartAsync(productService: false, Flags(flags));
        var switches = service.Resolve<IServiceCacheSwitches>();
        return new Evaluated(switches);
    }

    private static Dictionary<string, string?> Flags(Dictionary<string, string> flags) =>
        flags.ToDictionary(flag => $"Features:FlagValues:{flag.Key}", flag => (string?)flag.Value);

    /// <summary>
    /// The answers the host's switches gave, kept once the host is gone.
    /// </summary>
    private sealed class Evaluated(IServiceCacheSwitches switches) : IServiceCacheSwitches
    {
        private readonly Dictionary<(string, string), (bool Caches, bool Guards)> _answers = Answers(switches);

        public bool Caches(string service, string resource) => _answers[(service, resource)].Caches;

        public bool GuardsWrites(string service, string resource) => _answers[(service, resource)].Guards;

        private static Dictionary<(string, string), (bool, bool)> Answers(IServiceCacheSwitches switches)
        {
            var answers = new Dictionary<(string, string), (bool, bool)>();

            foreach (var service in new[] { Shelf, "lending-service" })
            {
                foreach (var resource in new[] { "book", "loan" })
                {
                    answers[(service, resource)] = (switches.Caches(service, resource), switches.GuardsWrites(service, resource));
                }
            }

            return answers;
        }
    }
}
