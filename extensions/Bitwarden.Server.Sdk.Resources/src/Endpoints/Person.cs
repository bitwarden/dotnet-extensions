using Bitwarden.Server.Sdk.Context;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// The person a request is made for, bound as a minimal-API handler's parameter.
/// </summary>
/// <param name="Id">The person's user identifier.</param>
public readonly record struct Person(Guid Id)
{
    /// <summary>
    /// Binds the person from the request's context.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <returns>The person.</returns>
    /// <exception cref="ForbiddenException">The request names nobody.</exception>
    public static ValueTask<Person> BindAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.RequestServices.GetRequiredService<IContext>().UserId is { } user
            ? ValueTask.FromResult(new Person(user))
            : throw new ForbiddenException("The person is required.");
    }

    /// <summary>
    /// The person's user identifier.
    /// </summary>
    public static implicit operator Guid(Person person) => person.Id;
}
