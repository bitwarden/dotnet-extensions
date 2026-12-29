namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// The part of the request a simple value is read from.
/// </summary>
internal enum ValuePlace
{
    /// <summary>
    /// The route if the template names it, otherwise the query.
    /// </summary>
    RouteOrQuery,
    Route,
    Query,
    Header,
}
