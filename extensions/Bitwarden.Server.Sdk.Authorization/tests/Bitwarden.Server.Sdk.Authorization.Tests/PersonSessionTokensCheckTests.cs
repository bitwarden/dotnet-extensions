using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// Once the host has started, a product service's Bearer scheme options are built, so one the person check can't hook
/// stops the service; a domain service's are left alone.
/// </summary>
public sealed class PersonSessionTokensCheckTests
{
    private static IOptionsMonitor<JwtBearerOptions> Options(bool isProductService, Type? eventsType)
    {
        var services = new ServiceCollection();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure(options => options.EventsType = eventsType);
        services.AddSingleton<IPostConfigureOptions<JwtBearerOptions>>(
            new PersonSessionTokens(new TestServiceIdentity(isProductService)));
        return services.BuildServiceProvider().GetRequiredService<IOptionsMonitor<JwtBearerOptions>>();
    }

    [Fact]
    public async Task Started_ProductServiceWithEventsType_Throws()
    {
        var check = new PersonSessionTokensCheck(
            new TestServiceIdentity(isProductService: true), Options(isProductService: true, typeof(JwtBearerEvents)));

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            check.StartedAsync(TestContext.Current.CancellationToken));

        Assert.Equal(PersonSessionTokens.EventsTypeRefused, refusal.Message);
    }

    [Fact]
    public async Task Started_ProductServiceWithEvents_Starts()
    {
        var check = new PersonSessionTokensCheck(
            new TestServiceIdentity(isProductService: true), Options(isProductService: true, eventsType: null));

        await check.StartedAsync(TestContext.Current.CancellationToken);
    }

    // A domain service's options aren't built here: nothing in it depends on the person check.
    [Fact]
    public async Task Started_DomainService_OptionsNotBuilt()
    {
        var built = false;
        var services = new ServiceCollection();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme).Configure(_ => built = true);
        var check = new PersonSessionTokensCheck(
            new TestServiceIdentity(isProductService: false),
            services.BuildServiceProvider().GetRequiredService<IOptionsMonitor<JwtBearerOptions>>());

        await check.StartedAsync(TestContext.Current.CancellationToken);

        Assert.False(built);
    }
}
