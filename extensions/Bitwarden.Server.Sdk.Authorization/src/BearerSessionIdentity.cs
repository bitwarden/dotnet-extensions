using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// Types the Bearer scheme's identity <c>Bearer</c>, the type <see cref="CallerSession"/> believes.
/// </summary>
/// <remarks>
/// The token handler would otherwise type it with a default another handler could use as well. Set on the Bearer
/// scheme only, after every other configuration of it.
/// </remarks>
internal sealed class BearerSessionIdentity : IPostConfigureOptions<JwtBearerOptions>
{
    public void PostConfigure(string? name, JwtBearerOptions options)
    {
        if (name != JwtBearerDefaults.AuthenticationScheme)
        {
            return;
        }

        options.TokenValidationParameters.AuthenticationType = CallerSession.BearerType;
    }
}
