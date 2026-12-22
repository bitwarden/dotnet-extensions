using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// Only identities of a trusted authentication type are believed: the Bearer scheme's, and those a service names.
/// </summary>
public sealed class CallerSessionTests
{
    private static ClaimsIdentity Identity(string? authenticationType, string subject = "a1000000-0000-4000-8000-00000000000a") =>
        new([new Claim("sub", subject)], authenticationType);

    [Fact]
    public void Of_ABearerIdentity_IsTheWholePrincipal()
    {
        var user = new ClaimsPrincipal(Identity("Bearer"));

        Assert.Same(user, CallerSession.Of(user, services: null));
    }

    [Fact]
    public void Of_AnotherType_Null()
    {
        Assert.Null(CallerSession.Of(new ClaimsPrincipal(Identity("Cookies")), services: null));
    }

    [Fact]
    public void Of_Unauthenticated_Null()
    {
        Assert.Null(CallerSession.Of(new ClaimsPrincipal(Identity(null)), services: null));
    }

    [Fact]
    public void Of_NoPrincipal_Null()
    {
        Assert.Null(CallerSession.Of(null, services: null));
    }

    [Fact]
    public void Of_ABearerIdentityBesideAnother_OnlyTheBearers()
    {
        var user = new ClaimsPrincipal([Identity("Bearer", "bearer-subject"), Identity("Cookies", "cookie-subject")]);

        var session = CallerSession.Of(user, services: null);

        Assert.Equal(["bearer-subject"], session!.FindAll("sub").Select(claim => claim.Value));
    }

    [Fact]
    public void Of_ATypeTheServiceNames_Believed()
    {
        using var services = new ServiceCollection()
            .Configure<CallerAuthorizationOptions>(options => options.TrustedAuthenticationTypes.Add("ApiKey"))
            .BuildServiceProvider();
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(Identity("ApiKey")), RequestServices = services };

        Assert.Same(http.User, CallerSession.Of(http));
    }

    [Fact]
    public void Of_ATypeAnotherServiceNames_NotBelieved()
    {
        using var services = new ServiceCollection()
            .Configure<CallerAuthorizationOptions>(options => options.TrustedAuthenticationTypes.Add("ApiKey"))
            .BuildServiceProvider();
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(Identity("Cookies")), RequestServices = services };

        Assert.Null(CallerSession.Of(http));
    }
}
