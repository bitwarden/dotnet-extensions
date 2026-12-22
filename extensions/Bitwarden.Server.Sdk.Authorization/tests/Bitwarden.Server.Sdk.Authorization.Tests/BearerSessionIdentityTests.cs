using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// The Bearer scheme's identity is typed <c>Bearer</c>, the type the package believes; no other scheme is touched.
/// </summary>
public sealed class BearerSessionIdentityTests
{
    [Fact]
    public void PostConfigure_TheBearerScheme_TypesItsIdentityBearer()
    {
        var options = new JwtBearerOptions();
        options.TokenValidationParameters.AuthenticationType = "AuthenticationTypes.Federation";

        new BearerSessionIdentity().PostConfigure(JwtBearerDefaults.AuthenticationScheme, options);

        Assert.Equal("Bearer", options.TokenValidationParameters.AuthenticationType);
    }

    [Fact]
    public void PostConfigure_AnotherScheme_LeftAlone()
    {
        var options = new JwtBearerOptions();

        new BearerSessionIdentity().PostConfigure("Other", options);

        Assert.Null(options.TokenValidationParameters.AuthenticationType);
    }
}
