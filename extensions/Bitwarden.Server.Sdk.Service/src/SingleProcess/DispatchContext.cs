using Microsoft.AspNetCore.Http.Features;

namespace Bitwarden.Server.Sdk.Service.SingleProcess;

/// <summary>
/// One request the host's server received: the service it is for, and that service's own context for it.
/// </summary>
/// <param name="Application">The service's pipeline; null when no started service listens on the request's port.</param>
/// <param name="Context">The service's context for the request; null with <paramref name="Application"/>.</param>
/// <param name="Features">The request's features, for answering one no service takes.</param>
internal sealed record DispatchContext(IServiceApplication? Application, object? Context, IFeatureCollection Features);
