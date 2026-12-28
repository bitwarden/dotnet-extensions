namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// A rule checked against every endpoint at startup, once all of them are built.
/// </summary>
public interface IStandardEndpointCheck
{
    /// <summary>
    /// Adds the problems found in the service's endpoints to <paramref name="problems"/>.
    /// </summary>
    /// <param name="endpoints">Every endpoint the service maps.</param>
    /// <param name="problems">The problems found so far. Any problem stops the service starting.</param>
    void Check(IReadOnlyList<Microsoft.AspNetCore.Http.Endpoint> endpoints, ICollection<string> problems);
}
