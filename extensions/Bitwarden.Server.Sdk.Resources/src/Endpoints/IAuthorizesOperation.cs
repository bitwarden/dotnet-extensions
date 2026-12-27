using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// An attribute that decides, before a request is bound, whether the caller may invoke the operation it
/// is on.
/// </summary>
public interface IAuthorizesOperation
{
    /// <summary>
    /// Refuses the request by throwing, or returns to let it through.
    /// </summary>
    /// <param name="context">The request.</param>
    ValueTask AuthorizeAsync(HttpContext context);
}
