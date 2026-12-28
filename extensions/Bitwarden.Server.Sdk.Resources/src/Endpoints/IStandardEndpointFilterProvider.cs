using System.Reflection;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// Provides a filter that runs between the platform's checks and the handler of a standard endpoint.
/// </summary>
public interface IStandardEndpointFilterProvider
{
    /// <summary>
    /// The filter for a handler, or null when none applies.
    /// </summary>
    /// <param name="method">The handler.</param>
    /// <param name="problems">The problems found so far. Any problem stops the service starting.</param>
    /// <returns>The filter, or null.</returns>
    IEndpointFilter? For(MethodInfo method, ICollection<string> problems);
}
