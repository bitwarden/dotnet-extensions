using Bitwarden.Server.Sdk.Context;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// The user a request is made for, bound as a minimal-API handler's parameter.
/// </summary>
/// <param name="Id">The user's identifier.</param>
public readonly record struct CurrentUser(Guid Id)
{
    /// <summary>
    /// Binds the user from the request's context.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <returns>The user.</returns>
    /// <exception cref="ForbiddenException">The request names no user.</exception>
    public static ValueTask<CurrentUser> BindAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.RequestServices.GetRequiredService<IContext>().UserId is { } id
            ? ValueTask.FromResult(new CurrentUser(id))
            : throw new ForbiddenException("The user is required.");
    }

    /// <summary>
    /// The user's identifier.
    /// </summary>
    public static implicit operator Guid(CurrentUser user) => user.Id;
}
