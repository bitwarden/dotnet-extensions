using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// The part of a request's principal this package believes: its identities of a trusted authentication type.
/// </summary>
/// <remarks>
/// <para>
/// <c>HttpContext.User</c> is whatever authentication put there, from whichever scheme ran: the default one, or one
/// an operation names for itself, whose identities are merged in. Reading claims from it as it stands would believe
/// any scheme a host adds. Reading them from here believes the Bearer scheme's identity, which
/// <see cref="BearerSessionIdentity"/> types, and those a service names in
/// <see cref="CallerAuthorizationOptions.TrustedAuthenticationTypes"/>.
/// </para>
/// </remarks>
internal static class CallerSession
{
    /// <summary>
    /// The authentication type of the Bearer scheme's identity.
    /// </summary>
    internal const string BearerType = JwtBearerDefaults.AuthenticationScheme;

    /// <summary>
    /// The request's believed identities, or null when it has none.
    /// </summary>
    /// <param name="http">The request.</param>
    internal static ClaimsPrincipal? Of(HttpContext http) => Of(http.User, http.RequestServices);

    /// <summary>
    /// A principal's believed identities, or null when it has none.
    /// </summary>
    /// <param name="user">The principal authentication left.</param>
    /// <param name="services">The request's services, which hold the service's own trusted types; null for none.</param>
    internal static ClaimsPrincipal? Of(ClaimsPrincipal? user, IServiceProvider? services)
    {
        if (user is null)
        {
            return null;
        }

        var trusted = services?.GetService<IOptions<CallerAuthorizationOptions>>()?.Value.TrustedAuthenticationTypes;
        var all = user.Identities.ToList();
        var believed = all.Where(identity => identity.IsAuthenticated
                && (identity.AuthenticationType == BearerType || trusted?.Contains(identity.AuthenticationType!) == true))
            .ToList();

        return believed.Count == 0
            ? null
            : believed.Count == all.Count
                ? user
                : new ClaimsPrincipal(believed);
    }
}
