using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Service.Tests;

/// <summary>
/// A scheme is a service's default only when the service configures it as one, without a process-wide switch.
/// </summary>
public sealed class DefaultSchemeTests
{
    private const string SuppressAutoDefaultScheme = "Microsoft.AspNetCore.Authentication.SuppressAutoDefaultScheme";

    [Fact]
    public async Task Build_DefaultSchemeUnchanged_BearerIsEveryDefault()
    {
        var schemes = Schemes(_ => { });

        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, (await schemes.GetDefaultAuthenticateSchemeAsync())?.Name);
        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, (await schemes.GetDefaultChallengeSchemeAsync())?.Name);
        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, (await schemes.GetDefaultForbidSchemeAsync())?.Name);
    }

    // The bearer scheme is the only one registered, which is when ASP.NET Core would make it the default by itself.
    [Fact]
    public async Task Build_DefaultSchemeCleared_NoDefaultWithoutTheProcessSwitch()
    {
        var schemes = Schemes(options => options.DefaultScheme = null);

        Assert.Single(await schemes.GetAllSchemesAsync());
        Assert.Null(await schemes.GetDefaultAuthenticateSchemeAsync());
        Assert.Null(await schemes.GetDefaultChallengeSchemeAsync());
        Assert.Null(await schemes.GetDefaultForbidSchemeAsync());
        Assert.Null(await schemes.GetDefaultSignInSchemeAsync());
        Assert.Null(await schemes.GetDefaultSignOutSchemeAsync());
        Assert.False(AppContext.TryGetSwitch(SuppressAutoDefaultScheme, out var suppressed) && suppressed);
    }

    // A default configured for one action still names its scheme, and forbidding falls back to challenging, as
    // ASP.NET Core's own provider has it.
    [Fact]
    public async Task Build_OnlyChallengeConfigured_ChallengeAndForbidHaveADefault()
    {
        var schemes = Schemes(options =>
        {
            options.DefaultScheme = null;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        });

        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, (await schemes.GetDefaultChallengeSchemeAsync())?.Name);
        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, (await schemes.GetDefaultForbidSchemeAsync())?.Name);
        Assert.Null(await schemes.GetDefaultAuthenticateSchemeAsync());
        Assert.Null(await schemes.GetDefaultSignInSchemeAsync());
    }

    private static IAuthenticationSchemeProvider Schemes(Action<AuthenticationOptions> configure) =>
        new Probe(configure).Build().Services.GetRequiredService<IAuthenticationSchemeProvider>();

    private sealed class Probe(Action<AuthenticationOptions> configure) : Service("scheme-probe", "Scheme Probe", [])
    {
        protected override WebApplicationBuilder CreateBuilder()
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
            builder.WebHost.UseTestServer();
            return builder;
        }

        protected override void ConfigureServices(IServiceCollection services) => services.Configure(configure);
    }
}
