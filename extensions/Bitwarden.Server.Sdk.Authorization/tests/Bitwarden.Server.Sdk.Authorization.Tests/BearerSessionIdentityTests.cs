using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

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
