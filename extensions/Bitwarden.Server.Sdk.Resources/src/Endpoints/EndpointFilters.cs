namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// The number of endpoint filters an endpoint has besides the platform's own.
/// </summary>
/// <param name="Count">The filters, not counting the platform's.</param>
internal sealed record EndpointFilters(int Count);
